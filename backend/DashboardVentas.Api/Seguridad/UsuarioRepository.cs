using Dapper;
using DashboardVentas.Api.Data;

namespace DashboardVentas.Api.Seguridad;

public sealed class Usuario
{
    public int UsuarioId { get; set; }
    public string Email { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string HashClave { get; set; } = "";
    public string Rol { get; set; } = "";
    public bool Activo { get; set; }
    public short IntentosFallidos { get; set; }
    public DateTime? BloqueadoHasta { get; set; }
}

/// <summary>Acceso a seguridad.usuario. El correo se compara sin distinguir mayúsculas.</summary>
public sealed class UsuarioRepository(DbConnectionFactory db)
{
    public const int MaxIntentos = 5;
    public static readonly TimeSpan DuracionBloqueo = TimeSpan.FromMinutes(15);

    private const string Columnas = """
        usuario_id AS usuarioid, email, nombre, hash_clave AS hashclave, rol, activo,
        intentos_fallidos AS intentosfallidos, bloqueado_hasta AS bloqueadohasta
        """;

    public async Task<Usuario?> PorEmailAsync(string email)
    {
        await using var cn = db.Crear();
        return await cn.QuerySingleOrDefaultAsync<Usuario>(
            $"SELECT {Columnas} FROM seguridad.usuario WHERE lower(email) = lower(@email)", new { email });
    }

    public async Task<Usuario?> PorIdAsync(int id)
    {
        await using var cn = db.Crear();
        return await cn.QuerySingleOrDefaultAsync<Usuario>(
            $"SELECT {Columnas} FROM seguridad.usuario WHERE usuario_id = @id", new { id });
    }

    public async Task CrearAsync(string email, string nombre, string hash, string rol)
    {
        await using var cn = db.Crear();
        await cn.ExecuteAsync(
            "INSERT INTO seguridad.usuario (email, nombre, hash_clave, rol) VALUES (@email, @nombre, @hash, @rol)",
            new { email = email.Trim().ToLowerInvariant(), nombre, hash, rol });
    }

    public async Task ActualizarHashAsync(int id, string hash)
    {
        await using var cn = db.Crear();
        await cn.ExecuteAsync("UPDATE seguridad.usuario SET hash_clave = @hash WHERE usuario_id = @id", new { id, hash });
    }

    /// <summary>Suma un intento fallido; al llegar a MaxIntentos bloquea la cuenta DuracionBloqueo.</summary>
    public async Task RegistrarFalloAsync(int id)
    {
        await using var cn = db.Crear();
        await cn.ExecuteAsync("""
            UPDATE seguridad.usuario
               SET intentos_fallidos = intentos_fallidos + 1,
                   bloqueado_hasta = CASE WHEN intentos_fallidos + 1 >= @max THEN now() + @bloqueo ELSE bloqueado_hasta END
             WHERE usuario_id = @id
            """, new { id, max = MaxIntentos, bloqueo = DuracionBloqueo });
    }

    public async Task RegistrarAccesoAsync(int id)
    {
        await using var cn = db.Crear();
        await cn.ExecuteAsync("""
            UPDATE seguridad.usuario
               SET intentos_fallidos = 0, bloqueado_hasta = NULL, ultimo_acceso = now()
             WHERE usuario_id = @id
            """, new { id });
    }
}
