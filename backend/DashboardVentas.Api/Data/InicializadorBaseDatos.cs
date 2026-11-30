using System.Reflection;
using Dapper;

namespace DashboardVentas.Api.Data;

/// <summary>
/// Al arrancar, si la base está vacía (no existe ventas.pedido), ejecuta database/01_esquema.sql
/// y, si se pide, database/02_datos_demo.sql. Así en Neon no hace falta instalar psql:
/// basta con desplegar la API una vez con BaseDatos__InicializarSiVacia=true.
/// Un bloqueo consultivo (pg_advisory_lock) evita que dos instancias lo hagan a la vez.
/// </summary>
public static class InicializadorBaseDatos
{
    private const long ClaveBloqueo = 20261130;

    public static async Task EjecutarAsync(IServiceProvider sp)
    {
        var cfg = sp.GetRequiredService<IConfiguration>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("InicializadorBaseDatos");
        if (!cfg.GetValue("BaseDatos:InicializarSiVacia", false))
        {
            return;
        }

        await using var cn = sp.GetRequiredService<DbConnectionFactory>().Crear();
        await cn.OpenAsync();
        await cn.ExecuteAsync("SELECT pg_advisory_lock(@k)", new { k = ClaveBloqueo });
        try
        {
            var existe = await cn.ExecuteScalarAsync<bool>("SELECT to_regclass('ventas.pedido') IS NOT NULL");
            if (existe)
            {
                log.LogInformation("Base de datos ya inicializada: no se ejecutan scripts.");
                return;
            }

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
        finally
        {
            await cn.ExecuteAsync("SELECT pg_advisory_unlock(@k)", new { k = ClaveBloqueo });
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
