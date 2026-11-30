namespace DashboardVentas.Api.Services;

/// <summary>
/// Hora legal de Colombia: UTC-5 fijo (sin horario de verano desde 1993).
/// Se resuelve por IANA ("America/Bogota") o Windows ("SA Pacific Standard Time");
/// si ninguna existe en el host (contenedores mínimos), se usa el desfase fijo.
/// </summary>
public static class ZonaHorariaColombia
{
    public static readonly TimeSpan Desfase = TimeSpan.FromHours(-5);

    public static readonly TimeZoneInfo Zona =
        TimeZoneInfo.TryFindSystemTimeZoneById("America/Bogota", out var z) ? z :
        TimeZoneInfo.TryFindSystemTimeZoneById("SA Pacific Standard Time", out z) ? z :
        TimeZoneInfo.CreateCustomTimeZone("COT", Desfase, "Hora de Colombia", "COT");

    public static DateTimeOffset Ahora() => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zona);

    public static DateOnly Hoy() => DateOnly.FromDateTime(Ahora().DateTime);

    /// <summary>Convierte un DATETIME2 "hora Colombia" (sin offset) leído de SQL en DateTimeOffset -05:00.</summary>
    public static DateTimeOffset DesdeLocal(DateTime fechaCo) =>
        new(DateTime.SpecifyKind(fechaCo, DateTimeKind.Unspecified), Desfase);
}
