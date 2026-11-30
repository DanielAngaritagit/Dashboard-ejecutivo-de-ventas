using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using DashboardVentas.Api.Data;
using DashboardVentas.Api.Services;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// ---------- Servicios ----------
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    });
builder.Services.AddProblemDetails();

builder.Services.AddSingleton<SqlConnectionFactory>();
builder.Services.AddSingleton<Seudonimizador>();
builder.Services.AddScoped<DashboardRepository>();

// Caché de salida: misma combinación de filtros → misma respuesta durante 60 s
builder.Services.AddOutputCache(o =>
    o.AddPolicy("Filtros", p => p.Expire(TimeSpan.FromSeconds(60)).SetVaryByQuery("*")));

// CORS: sólo los orígenes donde se sirve el frontend (Apache)
var origenes = builder.Configuration.GetSection("Cors:OrigenesPermitidos").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origenes).WithMethods("GET").AllowAnyHeader()));

// Límite de peticiones por IP (protege SQL Server de abusos)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

// Autenticación: en producción proteger con JWT / Entra ID, p. ej.:
// builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(...);
// builder.Services.AddAuthorization();  y [Authorize] en el controlador.

var app = builder.Build();

// ---------- Pipeline ----------
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseStatusCodePages();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Cache-Control"] = "no-store";       // datos sensibles: no cachear en proxies/navegador
    await next();
});
app.UseCors();
app.UseRateLimiter();
app.UseOutputCache();

app.MapControllers();
app.MapGet("/salud", () => Results.Ok(new { estado = "ok", horaColombia = ZonaHorariaColombia.Ahora() }));

app.Run();
