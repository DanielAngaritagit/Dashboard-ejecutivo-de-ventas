using DashboardVentas.Api.Data;
using DashboardVentas.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace DashboardVentas.Api.Controllers;

/// <summary>
/// Endpoints JSON agregados para el tablero ejecutivo.
/// Ejemplo: GET /api/dashboard/resumen?desde=2026-01-01&amp;hasta=2026-11-30&amp;departamento=Antioquia&amp;granularidad=trimestre
/// </summary>
[ApiController]
[Route("api/dashboard")]
[Produces("application/json")]
public sealed class DashboardController(DashboardRepository repo) : ControllerBase
{
    /// <summary>Listas para los filtros (categorías, departamentos→ciudades, segmentos, métodos de pago).</summary>
    [HttpGet("catalogos")]
    [OutputCache(Duration = 600)]
    public async Task<ActionResult<CatalogosDto>> Catalogos(CancellationToken ct)
        => Ok(await repo.ObtenerCatalogosAsync(ct));

    /// <summary>KPIs (actual y periodo anterior), tendencia, top 5, departamentos y métodos de pago.</summary>
    [HttpGet("resumen")]
    [OutputCache(PolicyName = "Filtros")]
    public async Task<ActionResult<ResumenDto>> Resumen([FromQuery] FiltroDashboard filtro, CancellationToken ct)
        => Ok(await repo.ObtenerResumenAsync(filtro.Normalizar(), ct));

    /// <summary>Detalle a nivel línea, con el cliente seudonimizado (Ley 1581). Máximo 50.000 filas.</summary>
    [HttpGet("detalle")]
    [OutputCache(PolicyName = "Filtros")]
    public async Task<ActionResult<DetalleDto>> Detalle([FromQuery] FiltroDashboard filtro, CancellationToken ct)
        => Ok(await repo.ObtenerDetalleAsync(filtro.Normalizar(), ct));
}
