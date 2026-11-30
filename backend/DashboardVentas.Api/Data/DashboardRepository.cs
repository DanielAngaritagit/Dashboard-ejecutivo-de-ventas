using Dapper;
using DashboardVentas.Api.Models;
using DashboardVentas.Api.Services;
using Microsoft.Data.SqlClient;

namespace DashboardVentas.Api.Data;

public sealed class SqlConnectionFactory(IConfiguration config)
{
    private readonly string _cs = config.GetConnectionString("DashboardVentas")
        ?? throw new InvalidOperationException("Falta ConnectionStrings:DashboardVentas");
    public SqlConnection Crear() => new(_cs);
}

/// <summary>
/// Consultas agregadas sobre ventas.vw_LineaVenta (única superficie de datos de la API).
/// Todo va parametrizado (sin concatenar valores del usuario) y con OPTION (RECOMPILE)
/// para que los filtros opcionales "(@x IS NULL OR col = @x)" usen buenos planes.
/// </summary>
public sealed class DashboardRepository(SqlConnectionFactory db, Seudonimizador seud)
{
    private const int TimeoutSeg = 30;

    /// Fragmento WHERE común. {d}/{h} = nombres de parámetros de la ventana [d, h).
    private static string Filtro(string d, string h) => $"""
        FechaCo >= @{d} AND FechaCo < @{h}
        AND (@Categoria    IS NULL OR Categoria    = @Categoria)
        AND (@Departamento IS NULL OR Departamento = @Departamento)
        AND (@Ciudad       IS NULL OR Ciudad       = @Ciudad)
        AND (@Segmento     IS NULL OR Segmento     = @Segmento)
        """;

    private static string SqlKpis(string d, string h) => $"""
        SELECT ISNULL(SUM(Cantidad * PrecioUnitario), 0)            AS VentaNeta,
               ISNULL(SUM(Cantidad * PrecioUnitario * TasaIva), 0)  AS Iva,
               ISNULL(SUM(Cantidad * CostoUnitario), 0)             AS Costo,
               COUNT(DISTINCT PedidoId)                             AS Pedidos,
               COUNT(DISTINCT ClienteId)                            AS ClientesActivos
        FROM ventas.vw_LineaVenta WHERE {Filtro(d, h)}
        OPTION (RECOMPILE);
        """;

    /// Churn = clientes que compraron en la ventana base y NO en la ventana actual / clientes de la base.
    private static string SqlChurn(string bd, string bh, string cd, string ch) => $"""
        WITH Base AS (SELECT DISTINCT ClienteId FROM ventas.vw_LineaVenta WHERE {Filtro(bd, bh)}),
             Act  AS (SELECT DISTINCT ClienteId FROM ventas.vw_LineaVenta WHERE {Filtro(cd, ch)})
        SELECT COUNT(*) AS ClientesBaseChurn,
               ISNULL(SUM(CASE WHEN a.ClienteId IS NULL THEN 1 ELSE 0 END), 0) AS ClientesPerdidos
        FROM Base b LEFT JOIN Act a ON a.ClienteId = b.ClienteId
        OPTION (RECOMPILE);
        """;

    public async Task<ResumenDto> ObtenerResumenAsync(FiltroDashboard f, CancellationToken ct)
    {
        var desde = f.Desde!.Value; var hasta = f.Hasta!.Value;
        int dias = hasta.DayNumber - desde.DayNumber + 1;
        var antDesde = desde.AddDays(-dias);
        var antAntDesde = antDesde.AddDays(-dias);

        var p = Parametros(f);
        p.Add("D",   desde.ToDateTime(TimeOnly.MinValue));
        p.Add("H",   hasta.AddDays(1).ToDateTime(TimeOnly.MinValue)); // exclusivo
        p.Add("AD",  antDesde.ToDateTime(TimeOnly.MinValue));
        p.Add("AAD", antAntDesde.ToDateTime(TimeOnly.MinValue));
        p.Add("Gran", f.Granularidad);
        p.Add("TopMetrica", f.TopMetrica);

        var sql = string.Join("\n",
            SqlKpis("D", "H"),                     // 1. KPIs periodo actual
            SqlKpis("AD", "D"),                    // 2. KPIs periodo anterior
            SqlChurn("AD", "D", "D", "H"),         // 3. churn actual
            SqlChurn("AAD", "AD", "AD", "D"),      // 4. churn anterior
            $"""
            -- 5. Tendencia mensual / trimestral
            SELECT x.Periodo,
                   SUM(Cantidad * PrecioUnitario)                    AS VentaNeta,
                   SUM(Cantidad * (PrecioUnitario - CostoUnitario))  AS UtilidadBruta,
                   SUM(Cantidad * PrecioUnitario * (1 + TasaIva))    AS VentaConIva,
                   COUNT(DISTINCT PedidoId)                          AS Pedidos
            FROM ventas.vw_LineaVenta
            CROSS APPLY (SELECT CASE WHEN @Gran = 'trimestre'
                                     THEN CONCAT(YEAR(FechaCo), '-T', DATEPART(QUARTER, FechaCo))
                                     ELSE CONVERT(CHAR(7), FechaCo, 126) END AS Periodo) x
            WHERE {Filtro("D", "H")}
            GROUP BY x.Periodo ORDER BY x.Periodo
            OPTION (RECOMPILE);

            -- 6. Top 5 productos
            SELECT TOP (5) Producto, MIN(Categoria) AS Categoria,
                   SUM(Cantidad) AS Unidades, SUM(Cantidad * PrecioUnitario) AS VentaNeta
            FROM ventas.vw_LineaVenta WHERE {Filtro("D", "H")}
            GROUP BY Producto
            ORDER BY CASE WHEN @TopMetrica = 'unidades' THEN SUM(Cantidad) END DESC,
                     SUM(Cantidad * PrecioUnitario) DESC
            OPTION (RECOMPILE);

            -- 7. Ventas por departamento
            SELECT Departamento, SUM(Cantidad * PrecioUnitario) AS VentaNeta, COUNT(DISTINCT PedidoId) AS Pedidos
            FROM ventas.vw_LineaVenta WHERE {Filtro("D", "H")}
            GROUP BY Departamento ORDER BY VentaNeta DESC
            OPTION (RECOMPILE);

            -- 8. Métodos de pago
            SELECT MetodoPago AS Metodo, SUM(Cantidad * PrecioUnitario * (1 + TasaIva)) AS VentaConIva,
                   COUNT(DISTINCT PedidoId) AS Pedidos
            FROM ventas.vw_LineaVenta WHERE {Filtro("D", "H")}
            GROUP BY MetodoPago ORDER BY VentaConIva DESC
            OPTION (RECOMPILE);
            """);

        await using var cn = db.Crear();
        using var r = await cn.QueryMultipleAsync(new CommandDefinition(sql, p, commandTimeout: TimeoutSeg, cancellationToken: ct));

        var kAct   = await r.ReadSingleAsync<KpisDto>();
        var kAnt   = await r.ReadSingleAsync<KpisDto>();
        var chAct  = await r.ReadSingleAsync<ChurnFila>();
        var chAnt  = await r.ReadSingleAsync<ChurnFila>();
        var tend   = (await r.ReadAsync<TendenciaFila>()).Select(t => new TendenciaDto(t.Periodo.Trim(), t.VentaNeta, t.UtilidadBruta, t.VentaConIva, t.Pedidos)).ToList();
        var top    = (await r.ReadAsync<TopFila>()).Select(t => new TopProductoDto(t.Producto, t.Categoria, t.Unidades, t.VentaNeta)).ToList();
        var deps   = (await r.ReadAsync<DepartamentoFila>()).Select(t => new DepartamentoDto(t.Departamento, t.VentaNeta, t.Pedidos)).ToList();
        var pagos  = (await r.ReadAsync<MetodoFila>()).Select(t => new MetodoPagoDto(t.Metodo, t.VentaConIva, t.Pedidos)).ToList();

        return new ResumenDto(
            new PeriodoDto(desde, hasta, antDesde, desde.AddDays(-1)),
            kAct with { ClientesBaseChurn = chAct.ClientesBaseChurn, ClientesPerdidos = chAct.ClientesPerdidos },
            kAnt with { ClientesBaseChurn = chAnt.ClientesBaseChurn, ClientesPerdidos = chAnt.ClientesPerdidos },
            tend, top, deps, pagos,
            ZonaHorariaColombia.Ahora());
    }

    public async Task<DetalleDto> ObtenerDetalleAsync(FiltroDashboard f, CancellationToken ct)
    {
        var p = Parametros(f);
        p.Add("D", f.Desde!.Value.ToDateTime(TimeOnly.MinValue));
        p.Add("H", f.Hasta!.Value.AddDays(1).ToDateTime(TimeOnly.MinValue));
        p.Add("Max", f.Max);

        var sql = $"""
            SELECT COUNT(*) FROM ventas.vw_LineaVenta WHERE {Filtro("D", "H")} OPTION (RECOMPILE);

            SELECT TOP (@Max) PedidoId, FechaCo, ClienteId, Segmento, Departamento, Ciudad, Categoria,
                   Producto, MetodoPago, Cantidad, PrecioUnitario, TasaIva
            FROM ventas.vw_LineaVenta WHERE {Filtro("D", "H")}
            ORDER BY FechaCo DESC, PedidoId DESC
            OPTION (RECOMPILE);
            """;

        await using var cn = db.Crear();
        using var r = await cn.QueryMultipleAsync(new CommandDefinition(sql, p, commandTimeout: TimeoutSeg, cancellationToken: ct));
        int total = await r.ReadSingleAsync<int>();
        var filas = (await r.ReadAsync<DetalleFila>()).Select(x =>
        {
            var sub = x.Cantidad * x.PrecioUnitario;
            var iva = Math.Round(sub * x.TasaIva, 0, MidpointRounding.AwayFromZero); // COP sin centavos
            return new DetalleFilaDto(
                x.PedidoId, ZonaHorariaColombia.DesdeLocal(x.FechaCo),
                seud.Cliente(x.ClienteId),           // ← el id interno nunca sale de la API
                x.Segmento, x.Departamento, x.Ciudad, x.Categoria, x.Producto, x.MetodoPago,
                x.Cantidad, sub, iva, sub + iva);
        }).ToList();

        return new DetalleDto(total, total > filas.Count, filas);
    }

    public async Task<CatalogosDto> ObtenerCatalogosAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT Nombre FROM ventas.Categoria ORDER BY Nombre;
            SELECT Departamento, Nombre FROM ventas.Ciudad ORDER BY Departamento, Nombre;
            SELECT Nombre FROM ventas.Segmento ORDER BY SegmentoId;
            SELECT Nombre FROM ventas.MetodoPago ORDER BY MetodoPagoId;
            """;
        await using var cn = db.Crear();
        using var r = await cn.QueryMultipleAsync(new CommandDefinition(sql, commandTimeout: TimeoutSeg, cancellationToken: ct));
        var cats = (await r.ReadAsync<string>()).ToList();
        var ciudades = await r.ReadAsync<(string Departamento, string Nombre)>();
        var deps = ciudades.GroupBy(c => c.Departamento)
            .Select(g => new DepartamentoCatalogoDto(g.Key, g.Select(c => c.Nombre).ToList())).ToList();
        var segs = (await r.ReadAsync<string>()).ToList();
        var metodos = (await r.ReadAsync<string>()).ToList();
        return new CatalogosDto(cats, deps, segs, metodos);
    }

    private static DynamicParameters Parametros(FiltroDashboard f)
    {
        var p = new DynamicParameters();
        // NVARCHAR con tamaño fijo → planes reutilizables y sin conversiones implícitas
        p.Add("Categoria",    f.Categoria,    System.Data.DbType.String, size: 80);
        p.Add("Departamento", f.Departamento, System.Data.DbType.String, size: 80);
        p.Add("Ciudad",       f.Ciudad,       System.Data.DbType.String, size: 80);
        p.Add("Segmento",     f.Segmento,     System.Data.DbType.String, size: 40);
        return p;
    }

    // Filas intermedias (Dapper mapea por nombre de columna)
    private sealed class ChurnFila { public int ClientesBaseChurn { get; set; } public int ClientesPerdidos { get; set; } }
    private sealed class TendenciaFila { public string Periodo { get; set; } = ""; public decimal VentaNeta { get; set; } public decimal UtilidadBruta { get; set; } public decimal VentaConIva { get; set; } public int Pedidos { get; set; } }
    private sealed class TopFila { public string Producto { get; set; } = ""; public string Categoria { get; set; } = ""; public int Unidades { get; set; } public decimal VentaNeta { get; set; } }
    private sealed class DepartamentoFila { public string Departamento { get; set; } = ""; public decimal VentaNeta { get; set; } public int Pedidos { get; set; } }
    private sealed class MetodoFila { public string Metodo { get; set; } = ""; public decimal VentaConIva { get; set; } public int Pedidos { get; set; } }
    private sealed class DetalleFila
    {
        public long PedidoId { get; set; } public DateTime FechaCo { get; set; } public int ClienteId { get; set; }
        public string Segmento { get; set; } = ""; public string Departamento { get; set; } = ""; public string Ciudad { get; set; } = "";
        public string Categoria { get; set; } = ""; public string Producto { get; set; } = ""; public string MetodoPago { get; set; } = "";
        public int Cantidad { get; set; } public decimal PrecioUnitario { get; set; } public decimal TasaIva { get; set; }
    }
}
