using Dapper;
using DashboardVentas.Api.Models;
using DashboardVentas.Api.Services;
using Npgsql;

namespace DashboardVentas.Api.Data;

/// <summary>
/// Crea conexiones a PostgreSQL (Neon u otro). Acepta la cadena en formato Npgsql
/// ("Host=...;Username=...") o tal como la copia el panel de Neon ("postgresql://usuario:clave@host/db?sslmode=require").
/// </summary>
public sealed class DbConnectionFactory
{
    private readonly NpgsqlDataSource _ds;

    public DbConnectionFactory(IConfiguration config)
    {
        var cs = config.GetConnectionString("DashboardVentas") ?? config["DATABASE_URL"]
            ?? throw new InvalidOperationException("Falta ConnectionStrings__DashboardVentas (o DATABASE_URL).");
        _ds = NpgsqlDataSource.Create(Normalizar(cs));
    }

    public NpgsqlConnection Crear() => _ds.CreateConnection();

    /// <summary>Convierte una URL postgres(ql):// en cadena Npgsql. Si ya es formato Npgsql, la deja igual.</summary>
    public static string Normalizar(string cs)
    {
        cs = cs.Trim();
        if (!cs.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !cs.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return cs;
        }
        var uri = new Uri(cs);
        var cred = uri.UserInfo.Split(':', 2);
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(cred[0]),
            Password = cred.Length > 1 ? Uri.UnescapeDataString(cred[1]) : null,
            SslMode = SslMode.Require,   // Neon exige TLS
        };
        foreach (var par in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = par.Split('=', 2);
            if (kv[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase) && kv.Length == 2 &&
                Enum.TryParse<SslMode>(kv[1].Replace("-", ""), true, out var modo))
            {
                b.SslMode = modo;
            }
            // channel_binding y otros parámetros de libpq se ignoran: Npgsql negocia SCRAM solo.
        }
        return b.ConnectionString;
    }
}

/// <summary>
/// Consultas agregadas sobre ventas.vw_linea_venta (única superficie de datos de la API).
/// Todo va parametrizado; los filtros opcionales usan "(CAST(@x AS text) IS NULL OR col = @x)".
/// </summary>
public sealed class DashboardRepository(DbConnectionFactory db, Seudonimizador seud)
{
    private const int TimeoutSeg = 30;

    /// Fragmento WHERE común. {d}/{h} = nombres de parámetros de la ventana [d, h).
    private static string Filtro(string d, string h) => $"""
        fecha_co >= @{d} AND fecha_co < @{h}
        AND (CAST(@Categoria    AS text) IS NULL OR categoria    = @Categoria)
        AND (CAST(@Departamento AS text) IS NULL OR departamento = @Departamento)
        AND (CAST(@Ciudad       AS text) IS NULL OR ciudad       = @Ciudad)
        AND (CAST(@Segmento     AS text) IS NULL OR segmento     = @Segmento)
        """;

    private static string SqlKpis(string d, string h) => $"""
        SELECT COALESCE(SUM(cantidad * precio_unitario), 0)            AS ventaneta,
               COALESCE(SUM(cantidad * precio_unitario * tasa_iva), 0) AS iva,
               COALESCE(SUM(cantidad * costo_unitario), 0)             AS costo,
               COUNT(DISTINCT pedido_id)::int                          AS pedidos,
               COUNT(DISTINCT cliente_id)::int                         AS clientesactivos
        FROM ventas.vw_linea_venta WHERE {Filtro(d, h)};
        """;

    /// Churn = clientes que compraron en la ventana base y NO en la ventana actual / clientes de la base.
    private static string SqlChurn(string bd, string bh, string cd, string ch) => $"""
        WITH base AS (SELECT DISTINCT cliente_id FROM ventas.vw_linea_venta WHERE {Filtro(bd, bh)}),
             act  AS (SELECT DISTINCT cliente_id FROM ventas.vw_linea_venta WHERE {Filtro(cd, ch)})
        SELECT COUNT(*)::int AS clientesbasechurn,
               COUNT(*) FILTER (WHERE a.cliente_id IS NULL)::int AS clientesperdidos
        FROM base b LEFT JOIN act a ON a.cliente_id = b.cliente_id;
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
            SELECT CASE WHEN @Gran = 'trimestre'
                        THEN to_char(fecha_co, 'YYYY') || '-T' || to_char(fecha_co, 'Q')
                        ELSE to_char(fecha_co, 'YYYY-MM') END                AS periodo,
                   SUM(cantidad * precio_unitario)                          AS ventaneta,
                   SUM(cantidad * (precio_unitario - costo_unitario))       AS utilidadbruta,
                   SUM(cantidad * precio_unitario * (1 + tasa_iva))         AS ventaconiva,
                   COUNT(DISTINCT pedido_id)::int                           AS pedidos
            FROM ventas.vw_linea_venta WHERE {Filtro("D", "H")}
            GROUP BY 1 ORDER BY 1;

            -- 6. Top 5 productos
            SELECT producto, MIN(categoria) AS categoria,
                   SUM(cantidad)::int AS unidades, SUM(cantidad * precio_unitario) AS ventaneta
            FROM ventas.vw_linea_venta WHERE {Filtro("D", "H")}
            GROUP BY producto
            ORDER BY CASE WHEN @TopMetrica = 'unidades' THEN SUM(cantidad) END DESC NULLS LAST,
                     SUM(cantidad * precio_unitario) DESC
            LIMIT 5;

            -- 7. Ventas por departamento
            SELECT departamento, SUM(cantidad * precio_unitario) AS ventaneta, COUNT(DISTINCT pedido_id)::int AS pedidos
            FROM ventas.vw_linea_venta WHERE {Filtro("D", "H")}
            GROUP BY departamento ORDER BY ventaneta DESC;

            -- 8. Métodos de pago
            SELECT metodo_pago AS metodo, SUM(cantidad * precio_unitario * (1 + tasa_iva)) AS ventaconiva,
                   COUNT(DISTINCT pedido_id)::int AS pedidos
            FROM ventas.vw_linea_venta WHERE {Filtro("D", "H")}
            GROUP BY metodo_pago ORDER BY ventaconiva DESC;
            """);

        await using var cn = db.Crear();
        using var r = await cn.QueryMultipleAsync(new CommandDefinition(sql, p, commandTimeout: TimeoutSeg, cancellationToken: ct));

        var kAct   = await r.ReadSingleAsync<KpisDto>();
        var kAnt   = await r.ReadSingleAsync<KpisDto>();
        var chAct  = await r.ReadSingleAsync<ChurnFila>();
        var chAnt  = await r.ReadSingleAsync<ChurnFila>();
        var tend   = (await r.ReadAsync<TendenciaFila>()).Select(t => new TendenciaDto(t.Periodo, t.VentaNeta, t.UtilidadBruta, t.VentaConIva, t.Pedidos)).ToList();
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
            SELECT COUNT(*)::int FROM ventas.vw_linea_venta WHERE {Filtro("D", "H")};

            SELECT pedido_id AS pedidoid, fecha_co AS fechaco, cliente_id AS clienteid, segmento, departamento, ciudad,
                   categoria, producto, metodo_pago AS metodopago, cantidad, precio_unitario AS preciounitario, tasa_iva AS tasaiva
            FROM ventas.vw_linea_venta WHERE {Filtro("D", "H")}
            ORDER BY fecha_co DESC, pedido_id DESC
            LIMIT @Max;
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
            SELECT nombre FROM ventas.categoria ORDER BY nombre;
            SELECT departamento, nombre FROM ventas.ciudad ORDER BY departamento, nombre;
            SELECT nombre FROM ventas.segmento ORDER BY segmento_id;
            SELECT nombre FROM ventas.metodo_pago ORDER BY metodo_pago_id;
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
        p.Add("Categoria",    f.Categoria,    System.Data.DbType.String);
        p.Add("Departamento", f.Departamento, System.Data.DbType.String);
        p.Add("Ciudad",       f.Ciudad,       System.Data.DbType.String);
        p.Add("Segmento",     f.Segmento,     System.Data.DbType.String);
        return p;
    }

    // Filas intermedias (Dapper mapea por nombre de columna, sin distinguir mayúsculas)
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
