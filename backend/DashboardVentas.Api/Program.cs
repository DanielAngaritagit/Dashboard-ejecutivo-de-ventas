using System.Text.Json;
using System.Threading.RateLimiting;
using DashboardVentas.Api.Data;
using DashboardVentas.Api.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// ---------- Servicios ----------
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.Services.AddProblemDetails();

builder.Services.AddSingleton<DbConnectionFactory>();
builder.Services.AddSingleton<Seudonimizador>();
builder.Services.AddScoped<DashboardRepository>();

// Caché de salida: misma combinación de filtros → misma respuesta durante 60 s
builder.Services.AddOutputCache(o =>
    o.AddPolicy("Filtros", p => p.Expire(TimeSpan.FromSeconds(60)).SetVaryByQuery("*")));

// CORS: sólo hace falta si el frontend se sirve desde otro origen (p. ej. Apache local).
// En Render el frontend lo sirve esta misma API, así que no se necesita.
var origenes = builder.Configuration.GetSection("Cors:OrigenesPermitidos").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origenes).WithMethods("GET").AllowAnyHeader()));

// Render (y casi cualquier PaaS) termina HTTPS en su proxy y reenvía por HTTP con X-Forwarded-*.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();   // la IP del proxy de Render no es fija
    o.KnownProxies.Clear();
});

// Límite de peticiones por IP real del cliente (protege la base de datos de abusos)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        ctx.Request.Path.StartsWithSegments("/api")
            ? RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("estaticos"));
});

var app = builder.Build();

// ---------- Pipeline ----------
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();   // Render ya redirige HTTP→HTTPS; no se usa UseHttpsRedirection (provocaría un bucle tras el proxy)
}
app.UseStatusCodePages();
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        h["Cache-Control"] = "no-store";   // datos de negocio: no cachear en proxies/navegador
    }
    await next();
});

// Frontend: wwwroot dentro del contenedor; en desarrollo, la carpeta frontend/ del repositorio.
var webRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (!Directory.Exists(webRoot))
{
    webRoot = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "frontend"));
}
if (Directory.Exists(webRoot))
{
    var fp = new PhysicalFileProvider(webRoot);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fp });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fp });
}

app.UseCors();
app.UseRateLimiter();
app.UseOutputCache();

app.MapControllers();
app.MapGet("/salud", () => Results.Ok(new { estado = "ok", horaColombia = ZonaHorariaColombia.Ahora() }));

// Crea las tablas (y datos demo) si la base está vacía — ver InicializadorBaseDatos
await InicializadorBaseDatos.EjecutarAsync(app.Services);

app.Run();
