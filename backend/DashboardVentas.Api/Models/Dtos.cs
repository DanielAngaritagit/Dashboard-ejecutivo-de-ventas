using System.ComponentModel.DataAnnotations;
using DashboardVentas.Api.Services;

namespace DashboardVentas.Api.Models;

/// <summary>Filtros comunes recibidos por query string. Las fechas son días calendario en hora de Colombia.</summary>
public sealed class FiltroDashboard : IValidatableObject
{
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }

    [StringLength(80)] public string? Categoria { get; set; }
    [StringLength(80)] public string? Departamento { get; set; }
    [StringLength(80)] public string? Ciudad { get; set; }
    [StringLength(40)] public string? Segmento { get; set; }

    [RegularExpression("^(mes|trimestre)$", ErrorMessage = "granularidad debe ser 'mes' o 'trimestre'.")]
    public string Granularidad { get; set; } = "mes";

    [RegularExpression("^(venta|unidades)$", ErrorMessage = "topMetrica debe ser 'venta' o 'unidades'.")]
    public string TopMetrica { get; set; } = "venta";

    [Range(1, 50_000)] public int Max { get; set; } = 10_000;

    /// <summary>Completa valores por defecto: últimos 12 meses (calendario de Colombia).</summary>
    public FiltroDashboard Normalizar()
    {
        var hoy = ZonaHorariaColombia.Hoy();
        Hasta ??= hoy;
        Desde ??= new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(-11);
        Categoria = Vacio(Categoria); Departamento = Vacio(Departamento);
        Ciudad = Vacio(Ciudad); Segmento = Vacio(Segmento);
        return this;
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext ctx)
    {
        if (Desde is { } d && Hasta is { } h)
        {
            if (d > h) yield return new("'desde' no puede ser posterior a 'hasta'.", [nameof(Desde)]);
            if (h.DayNumber - d.DayNumber > 366 * 3) yield return new("El rango máximo es de 3 años.", [nameof(Hasta)]);
        }
        if (Hasta is { } hh && hh > ZonaHorariaColombia.Hoy())
            yield return new("'hasta' no puede ser una fecha futura (hora de Colombia).", [nameof(Hasta)]);
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed record PeriodoDto(DateOnly Desde, DateOnly Hasta, DateOnly AnteriorDesde, DateOnly AnteriorHasta);

public sealed record KpisDto
{
    public decimal VentaNeta { get; init; }
    public decimal Iva { get; init; }
    public decimal VentaConIva => VentaNeta + Iva;
    public decimal Costo { get; init; }
    public decimal UtilidadBruta => VentaNeta - Costo;
    public decimal Margen => VentaNeta == 0 ? 0 : Math.Round(UtilidadBruta / VentaNeta, 6);
    public int Pedidos { get; init; }
    public decimal TicketPromedio => Pedidos == 0 ? 0 : Math.Round(VentaConIva / Pedidos, 2);
    public int ClientesActivos { get; init; }
    public int ClientesBaseChurn { get; init; }
    public int ClientesPerdidos { get; init; }
    public decimal ChurnRate => ClientesBaseChurn == 0 ? 0 : Math.Round((decimal)ClientesPerdidos / ClientesBaseChurn, 6);
}

public sealed record TendenciaDto(string Periodo, decimal VentaNeta, decimal UtilidadBruta, decimal VentaConIva, int Pedidos);
public sealed record TopProductoDto(string Producto, string Categoria, int Unidades, decimal VentaNeta);
public sealed record DepartamentoDto(string Departamento, decimal VentaNeta, int Pedidos);
public sealed record MetodoPagoDto(string Metodo, decimal VentaConIva, int Pedidos);

public sealed record ResumenDto(
    PeriodoDto Periodo,
    KpisDto Kpis,
    KpisDto KpisAnterior,
    IReadOnlyList<TendenciaDto> Tendencia,
    IReadOnlyList<TopProductoDto> TopProductos,
    IReadOnlyList<DepartamentoDto> Departamentos,
    IReadOnlyList<MetodoPagoDto> MetodosPago,
    DateTimeOffset GeneradoEn);

/// <summary>Fila de detalle. NO contiene PII: el cliente es un seudónimo HMAC.</summary>
public sealed record DetalleFilaDto(
    long Pedido, DateTimeOffset Fecha, string Cliente, string Segmento, string Departamento, string Ciudad,
    string Categoria, string Producto, string MetodoPago, int Cantidad, decimal Subtotal, decimal Iva, decimal Total);

public sealed record DetalleDto(int Total, bool Truncado, IReadOnlyList<DetalleFilaDto> Filas);

public sealed record DepartamentoCatalogoDto(string Nombre, IReadOnlyList<string> Ciudades);
public sealed record CatalogosDto(
    IReadOnlyList<string> Categorias,
    IReadOnlyList<DepartamentoCatalogoDto> Departamentos,
    IReadOnlyList<string> Segmentos,
    IReadOnlyList<string> MetodosPago);
