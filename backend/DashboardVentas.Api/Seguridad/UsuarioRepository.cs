using Dapper;
using DashboardVentas.Api.Data;

namespace DashboardVentas.Api.Seguridad;

public static class Roles
{
    public const string Administrador = "Administrador";
    public const string Gerente = "Gerente";
    public const string Demo = "Demo";
    public static readonly string[] Todos = [Administrador, Gerente, Demo];
}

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
    public DateTime? UltimoAcceso { get; set; }
    public DateTime Creado { get; set; }
    public Guid Sello { get; set; }
}

/// <summary>Acceso a seguridad.usuario y seguridad.ajuste. El correo se compara sin distinguir mayúsculas.</summary>
public sealed class UsuarioRepository(DbConnectionFactory db)
{
    public const int MaxIntentos = 5;
    public static readonly TimeSpan DuracionBloqueo = TimeSpan.FromMinutes(15);

    private const string Columnas = """
        usuario_id AS usuarioid, email, nombre, hash_clave AS hashclave, rol, activo,
        intentos_fallidos AS intentosfallidos, bloqueado_hasta AS bloqueadohasta,
        ultimo_acceso AS ultimoacceso, creado, sello
        """;

    public async Task<Usuario?> PorEmailAsync(string email)
    {
        await using var cn = db.Crear();
        return await cn.QuerySingleOrDefaultAsync<Usuario>(
            $"SELECT {Columnas} FROM seguridad.usuario WHERE lower(email) = lower(@email)", new { email = email.Trim() });
    }

    public async Task<Usuario?> PorIdAsync(int id)
    {
        await using var cn = db.Crear();
        return await cn.QuerySingleOrDefaultAsync<Usuario>(
            $"SELECT {Columnas} FROM seguridad.usuario WHERE usuario_id = @id", new { id });
    }

    public async Task<IReadOnlyList<Usuario>> ListarAsync()
    {
        await using var cn = db.Crear();
        return (await cn.QueryAsync<Usuario>($"SELECT {Columnas} FROM seguridad.usuario ORDER BY activo DESC, nombre")).ToList();
    }

    public async Task<long> ContarAsync()
    {
        await using var cn = db.Crear();
        return await cn.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.usuario");
    }

    public async Task<long> ContarAdministradoresActivosAsync()
    {
        await using var cn = db.Crear();
        return await cn.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM seguridad.usuario WHERE activo AND rol = @rol", new { rol = Roles.Administrador });
    }

    /// <summary>Crea el usuario. Devuelve null si el correo ya existe.</summary>
    public async Task<int?> CrearAsync(string email, string nombre, string hash, string rol)
    {
        await using var cn = db.Crear();
        return await cn.ExecuteScalarAsync<int?>("""
            INSERT INTO seguridad.usuario (email, nombre, hash_clave, rol) VALUES (@email, @nombre, @hash, @rol)
            ON CONFLICT DO NOTHING
            RETURNING usuario_id
            """, new { email = email.Trim().ToLowerInvariant(), nombre = nombre.Trim(), hash, rol });
    }

    /// <summary>Crea el primer administrador sólo si la tabla está vacía (atómico frente a peticiones simultáneas).</summary>
    public async Task<int?> CrearPrimerAdministradorAsync(string email, string nombre, string hash)
    {
        await using var cn = db.Crear();
        await cn.OpenAsync();
        await using var tx = await cn.BeginTransactionAsync();
        await cn.ExecuteAsync("LOCK TABLE seguridad.usuario IN EXCLUSIVE MODE", transaction: tx);
        if (await cn.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.usuario", transaction: tx) > 0)
        {
            return null;
        }
        var id = await cn.ExecuteScalarAsync<int>("""
            INSERT INTO seguridad.usuario (email, nombre, hash_clave, rol) VALUES (@email, @nombre, @hash, @rol)
            RETURNING usuario_id
            """, new { email = email.Trim().ToLowerInvariant(), nombre = nombre.Trim(), hash, rol = Roles.Administrador }, tx);
        await tx.CommitAsync();
        return id;
    }

    /// <summary>Actualiza nombre, rol y estado; renueva el sello (cierra sus sesiones) si cambian rol o estado.</summary>
    public async Task ActualizarAsync(int id, string nombre, string rol, bool activo)
    {
        await using var cn = db.Crear();
        await cn.ExecuteAsync("""
            UPDATE seguridad.usuario
               SET nombre = @nombre,
                   sello  = CASE WHEN rol <> @rol OR activo <> @activo THEN gen_random_uuid() ELSE sello END,
                   rol    = @rol,
                   activo = @activo
             WHERE usuario_id = @id
            """, new { id, nombre = nombre.Trim(), rol, activo });
    }

    /// <summary>Nueva contraseña: desbloquea la cuenta y renueva el sello (cierra las demás sesiones).</summary>
    public async Task<Guid> CambiarClaveAsync(int id, string hash)
    {
        await using var cn = db.Crear();
        return await cn.ExecuteScalarAsync<Guid>("""
            UPDATE seguridad.usuario
               SET hash_clave = @hash, sello = gen_random_uuid(), intentos_fallidos = 0, bloqueado_hasta = NULL
             WHERE usuario_id = @id
            RETURNING sello
            """, new { id, hash });
    }

    /// <summary>Sólo para re-hash transparente (mismo usuario, misma contraseña): no cierra sesiones.</summary>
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

    // ---------- Ajustes ----------
    public async Task<Dictionary<string, string>> AjustesAsync()
    {
        await using var cn = db.Crear();
        return (await cn.QueryAsync<(string Clave, string Valor)>("SELECT clave, valor FROM seguridad.ajuste"))
            .ToDictionary(x => x.Clave, x => x.Valor);
    }

    public async Task GuardarAjusteAsync(string clave, string? valor)
    {
        await using var cn = db.Crear();
        if (valor is null)
        {
            await cn.ExecuteAsync("DELETE FROM seguridad.ajuste WHERE clave = @clave", new { clave });
            return;
        }
        await cn.ExecuteAsync("""
            INSERT INTO seguridad.ajuste (clave, valor) VALUES (@clave, @valor)
            ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor, actualizado = now()
            """, new { clave, valor });
    }
}
