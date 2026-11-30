using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DashboardVentas.Api.Seguridad;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DashboardVentas.Api.Controllers;

public sealed class LoginDto
{
    [Required, EmailAddress, StringLength(150)] public string Email { get; set; } = "";
    [Required, StringLength(200)] public string Password { get; set; } = "";
    public bool Recordar { get; set; }
}

public sealed record UsuarioSesionDto(string Nombre, string Email, string Rol);

/// <summary>
/// Inicio y cierre de sesión con cookie HttpOnly + Secure + SameSite=Strict.
/// Contraseñas con PBKDF2 (ASP.NET Core Identity); bloqueo de 15 min tras 5 intentos fallidos;
/// límite de 10 intentos por minuto por IP.
/// </summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(
    UsuarioRepository repo,
    IPasswordHasher<Usuario> hasher,
    IConfiguration cfg,
    ILogger<AuthController> log) : ControllerBase
{
    private const string Generico = "Correo o contraseña incorrectos.";

    // Hash de una contraseña aleatoria: se verifica contra él cuando el correo no existe,
    // para que la respuesta tarde lo mismo y no revele qué correos están registrados.
    private static readonly string HashFicticio =
        new PasswordHasher<Usuario>().HashPassword(new Usuario(), Guid.NewGuid().ToString("N"));

    /// <summary>Configuración pública para la pantalla de login (aviso de demostración y credenciales demo).</summary>
    [AllowAnonymous]
    [HttpGet("config")]
    public IActionResult Config()
    {
        var mostrarDemo = cfg.GetValue("Auth:MostrarCredencialesDemo", false)
                          && !string.IsNullOrWhiteSpace(cfg["Auth:DemoEmail"]) && !string.IsNullOrEmpty(cfg["Auth:DemoPassword"]);
        return Ok(new
        {
            modoDemostracion = cfg.GetValue("Aplicacion:ModoDemostracion", true),
            demo = mostrarDemo ? new { email = cfg["Auth:DemoEmail"], password = cfg["Auth:DemoPassword"] } : null,
        });
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginDto dto)
    {
        var u = await repo.PorEmailAsync(dto.Email.Trim());
        if (u is null || !u.Activo)
        {
            hasher.VerifyHashedPassword(new Usuario(), HashFicticio, dto.Password);
            return Problema(StatusCodes.Status401Unauthorized, Generico);
        }

        if (u.BloqueadoHasta is { } hasta && hasta > DateTime.UtcNow)
        {
            var min = Math.Max(1, (int)Math.Ceiling((hasta - DateTime.UtcNow).TotalMinutes));
            return Problema(StatusCodes.Status429TooManyRequests,
                $"Cuenta bloqueada temporalmente por varios intentos fallidos. Intente de nuevo en {min} min.");
        }

        var res = hasher.VerifyHashedPassword(u, u.HashClave, dto.Password);
        if (res == PasswordVerificationResult.Failed)
        {
            await repo.RegistrarFalloAsync(u.UsuarioId);
            log.LogWarning("Intento de acceso fallido para el usuario {Id}", u.UsuarioId);
            return Problema(StatusCodes.Status401Unauthorized, Generico);
        }
        if (res == PasswordVerificationResult.SuccessRehashNeeded)
        {
            await repo.ActualizarHashAsync(u.UsuarioId, hasher.HashPassword(u, dto.Password));
        }
        await repo.RegistrarAccesoAsync(u.UsuarioId);

        var identidad = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, u.UsuarioId.ToString()),
            new Claim(ClaimTypes.Name, u.Nombre),
            new Claim(ClaimTypes.Email, u.Email),
            new Claim(ClaimTypes.Role, u.Rol),
        ], CookieAuthenticationDefaults.AuthenticationScheme);

        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identidad),
            new AuthenticationProperties
            {
                IsPersistent = dto.Recordar,                              // "Recordarme": sobrevive a cerrar el navegador
                ExpiresUtc = DateTimeOffset.UtcNow.Add(dto.Recordar ? TimeSpan.FromDays(7) : TimeSpan.FromHours(8)),
                AllowRefresh = true,
            });

        return Ok(new UsuarioSesionDto(u.Nombre, u.Email, u.Rol));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    /// <summary>Usuario de la sesión actual (401 si no hay sesión).</summary>
    [HttpGet("yo")]
    public IActionResult Yo() => Ok(new UsuarioSesionDto(
        User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Email) ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? ""));

    private ObjectResult Problema(int status, string detalle) =>
        Problem(detail: detalle, statusCode: status, title: status == 401 ? "No autorizado" : "Acceso bloqueado");
}
