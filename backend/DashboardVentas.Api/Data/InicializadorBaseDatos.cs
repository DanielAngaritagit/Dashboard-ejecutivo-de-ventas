using System.Reflection;
using Dapper;
using DashboardVentas.Api.Seguridad;

namespace DashboardVentas.Api.Data;

/// <summary>
/// Tareas de arranque sobre la base de datos:
///  1. Si está vacía (no existe ventas.pedido) y BaseDatos:InicializarSiVacia=true → 01_esquema.sql
///     y, si BaseDatos:CargarDatosDemo=true, 02_datos_demo.sql. Así en Neon no hace falta psql.
///  2. Siempre → 04_seguridad.sql (idempotente: tablas de usuarios y llaves de sesión).
///  3. Si no hay usuarios → escribe en el log el código para crear el primer administrador.
/// Un bloqueo consultivo (pg_advisory_lock) evita que dos instancias lo hagan a la vez.
/// </summary>
public static class InicializadorBaseDatos
{
    private const long ClaveBloqueo = 20261130;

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

        await AnunciarConfiguracionInicialAsync(sp, log);
    }

    /// <summary>
    /// Si no hay ningún usuario, escribe en el log el código de un solo uso para crear el primer
    /// administrador desde la pantalla de inicio de sesión (Render → Logs).
    /// </summary>
    private static async Task AnunciarConfiguracionInicialAsync(IServiceProvider sp, ILogger log)
    {
        if (await sp.GetRequiredService<UsuarioRepository>().ContarAsync() > 0)
        {
            return;
        }
        var codigo = sp.GetRequiredService<CodigoConfiguracionInicial>().Codigo;
        log.LogWarning("""

            ==================================================================
              CONFIGURACIÓN INICIAL: todavía no hay usuarios.
              Abra el tablero y cree la cuenta de administrador con este código:
                  {Codigo}
              (cambia cada vez que el servicio se reinicia)
            ==================================================================
            """, codigo);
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
