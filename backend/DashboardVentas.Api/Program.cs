using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using DashboardVentas.Api.Data;
using DashboardVentas.Api.Seguridad;
using DashboardVentas.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// ---------- Servicios ----------
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.Services.AddProblemDetails();

builder.Services.AddSingleton<DbConnectionFactory>();
builder.Services.AddSingleton<Seudonimizador>();
builder.Services.AddScoped<DashboardRepository>();
builder.Services.AddSingleton<UsuarioRepository>();
builder.Services.AddSingleton<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();
builder.Services.AddSingleton<CodigoConfiguracionInicial>();

// Llaves que cifran la cookie de sesión, guardadas en PostgreSQL (sobreviven a reinicios de Render)
builder.Services.AddDataProtection().SetApplicationName("dashboard-ventas");
builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp =>
    new ConfigureOptions<KeyManagementOptions>(o => o.XmlRepository = new PostgresXmlRepository(sp.GetRequiredService<DbConnectionFactory>())));

// ---------- Autenticación: cookie de sesión ----------
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "dv_sesion";
        o.Cookie.HttpOnly = true;                                   // inaccesible desde JavaScript
        o.Cookie.SameSite = SameSiteMode.Strict;                    // mitiga CSRF
        o.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        o.LoginPath = "/login.html";
        o.Events = new CookieAuthenticationEvents
        {
            // Las llamadas a la API reciben 401/403 en JSON; las páginas se redirigen al login.
            OnRedirectToLogin = ctx =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 401; return Task.CompletedTask; }
                ctx.Response.Redirect(ctx.RedirectUri);
                return Task.CompletedTask;
            },
            OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; },
            // Cada minuto se comprueba que el usuario siga activo y que su sello no haya cambiado
            // (desactivarlo, cambiar su rol o su contraseña cierra sus sesiones abiertas).
            OnValidatePrincipal = async ctx =>
            {
                if (DateTimeOffset.TryParse(ctx.Properties.GetString("validado"), out var t) &&
                    DateTimeOffset.UtcNow - t < TimeSpan.FromMinutes(1))
                {
                    return;
                }
                var repo = ctx.HttpContext.RequestServices.GetRequiredService<UsuarioRepository>();
                var id = int.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
                var u = id > 0 ? await repo.PorIdAsync(id) : null;
                if (u is null || !u.Activo || ctx.Principal?.FindFirstValue(Sesion.ClaimSello) != u.Sello.ToString())
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }
                ctx.Properties.SetString("validado", DateTimeOffset.UtcNow.ToString("O"));
                ctx.ShouldRenew = true;
            },
        };
    });

// Todo exige sesión salvo lo marcado como [AllowAnonymous] y los archivos de frontend/publico.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// Render (y casi cualquier PaaS) termina HTTPS en su proxy y reenvía por HTTP con X-Forwarded-*.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();   // la IP del proxy de Render no es fija
    o.KnownProxies.Clear();
});

// Límites de peticiones por IP real del cliente
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        ctx.Request.Path.StartsWithSegments("/api")
            ? RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("estaticos"));
    // Inicio de sesión: 10 intentos por minuto por IP (fuerza bruta)
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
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
var archivosTablero = new PhysicalFileProvider(webRoot);
var archivosPublicos = new PhysicalFileProvider(Path.Combine(webRoot, "publico"));

app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = archivosTablero });
// 1) Públicos (sin sesión): pantalla de login y sus recursos, p. ej. /login.html
app.UseStaticFiles(new StaticFileOptions { FileProvider = archivosPublicos });

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// 2) Protegidos (con sesión): el tablero. Al ir después de UseAuthorization, la política
//    por defecto también se aplica a estos archivos: sin sesión → redirección a /login.html.
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = archivosTablero,
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
});

app.MapControllers();
app.MapGet("/salud", () => Results.Ok(new { estado = "ok", horaColombia = ZonaHorariaColombia.Ahora() }))
   .AllowAnonymous();

// Esquema, datos demo (si la base está vacía), tablas de seguridad y cuentas iniciales
await InicializadorBaseDatos.EjecutarAsync(app.Services);

app.Run();
