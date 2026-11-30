using System.Reflection;
using Dapper;
using DashboardVentas.Api.Seguridad;
using Microsoft.AspNetCore.Identity;

namespace DashboardVentas.Api.Data;

/// <summary>
/// Tareas de arranque sobre la base de datos:
///  1. Si está vacía (no existe ventas.pedido) y BaseDatos:InicializarSiVacia=true → 01_esquema.sql
///     y, si BaseDatos:CargarDatosDemo=true, 02_datos_demo.sql. Así en Neon no hace falta psql.
///  2. Siempre → 04_seguridad.sql (idempotente: tablas de usuarios y llaves de sesión).
///  3. Siempre → crea las cuentas configuradas en Auth:Admin* y Auth:Demo* si no existen.
/// Un bloqueo consultivo (pg_advisory_lock) evita que dos instancias lo hagan a la vez.
/// </summary>
public static class InicializadorBaseDatos
{
    private const long ClaveBloqueo = 20261130;
    public const int LongitudMinimaClave = 12;

    public static async Task EjecutarAsync(IServiceProvider sp)
    {
        var cfg = sp.GetRequiredService<IConfiguration>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("InicializadorBaseDatos");

        await using var cn = sp.GetRequiredService<DbConnectionFactory>().Crear();
        await cn.OpenAsync();
        await cn.ExecuteAsync("SELECT pg_advisory_lock(@k)", new { k = ClaveBloqueo });
        try
        {
            if (cfg.GetValue("BaseDatos:InicializarSiVacia", false) &&
                !await cn.ExecuteScalarAsync<bool>("SELECT to_regclass('ventas.pedido') IS NOT NULL"))
            {
                log.LogWarning("Base vacía: creando esquema…");
                await using var tx = await cn.BeginTransactionAsync();
                await cn.ExecuteAsync(Leer("01_esquema.sql"), transaction: tx, commandTimeout: 120);
                if (cfg.GetValue("BaseDatos:CargarDatosDemo", false))
                {
                    log.LogWarning("Cargando datos de demostración…");
                    await cn.ExecuteAsync(Leer("02_datos_demo.sql"), transaction: tx, commandTimeout: 300);
                }
                await tx.CommitAsync();
                log.LogWarning("Base de datos inicializada.");
            }

            try
            {
                await cn.ExecuteAsync(Leer("04_seguridad.sql"), commandTimeout: 60);
            }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == "42501") // permiso denegado
            {
                // Con el usuario de sólo lectura (03_rol_lectura.sql) no se pueden crear objetos:
                // las tablas deben existir de antes (las crea el primer arranque con el usuario dueño).
                log.LogWarning("Sin permiso para crear las tablas de seguridad; se asume que ya existen.");
            }
        }
        finally
        {
            await cn.ExecuteAsync("SELECT pg_advisory_unlock(@k)", new { k = ClaveBloqueo });
        }

        await CrearCuentasAsync(sp, cfg, log);
    }

    private static async Task CrearCuentasAsync(IServiceProvider sp, IConfiguration cfg, ILogger log)
    {
        var repo = sp.GetRequiredService<UsuarioRepository>();
        var hasher = sp.GetRequiredService<IPasswordHasher<Usuario>>();

        var cuentas = new[]
        {
            (Email: cfg["Auth:AdminEmail"], Clave: cfg["Auth:AdminPassword"], Nombre: cfg["Auth:AdminNombre"] ?? "Administrador", Rol: "Administrador"),
            (Email: cfg["Auth:DemoEmail"],  Clave: cfg["Auth:DemoPassword"],  Nombre: cfg["Auth:DemoNombre"] ?? "Usuario demo",   Rol: "Demo"),
        };

        foreach (var c in cuentas)
        {
            if (string.IsNullOrWhiteSpace(c.Email) || string.IsNullOrEmpty(c.Clave))
            {
                continue;
            }
            if (c.Rol != "Demo" && c.Clave.Length < LongitudMinimaClave)
            {
                log.LogError("Auth:AdminPassword debe tener al menos {Min} caracteres: no se creó la cuenta {Email}.", LongitudMinimaClave, c.Email);
                continue;
            }
            var existente = await repo.PorEmailAsync(c.Email);
            if (existente is null)
            {
                await repo.CrearAsync(c.Email, c.Nombre, hasher.HashPassword(new Usuario(), c.Clave), c.Rol);
                log.LogWarning("Cuenta {Rol} creada: {Email}", c.Rol, c.Email);
            }
            else if (c.Rol == "Demo" &&
                     hasher.VerifyHashedPassword(existente, existente.HashClave, c.Clave) == PasswordVerificationResult.Failed)
            {
                // La cuenta demo sigue a la variable de entorno (sus credenciales se muestran en el login).
                // La del administrador NO se sobrescribe: se cambia desde la base o creando otra cuenta.
                await repo.ActualizarHashAsync(existente.UsuarioId, hasher.HashPassword(existente, c.Clave));
            }
        }

        await using var cn = sp.GetRequiredService<DbConnectionFactory>().Crear();
        if (await cn.ExecuteScalarAsync<long>("SELECT count(*) FROM seguridad.usuario WHERE activo") == 0)
        {
            log.LogError("No hay usuarios activos: nadie podrá iniciar sesión. Configure Auth__AdminEmail y Auth__AdminPassword.");
        }
    }

    private static string Leer(string archivo)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream("sql." + archivo)
            ?? throw new InvalidOperationException($"Script embebido no encontrado: {archivo}");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
