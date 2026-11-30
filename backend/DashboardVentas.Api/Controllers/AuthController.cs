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

public sealed class ConfiguracionInicialDto
{
    [Required, StringLength(20)] public string Codigo { get; set; } = "";
    [Required, StringLength(120, MinimumLength = 2)] public string Nombre { get; set; } = "";
    [Required, EmailAddress, StringLength(150)] public string Email { get; set; } = "";
    [Required, StringLength(200)] public string Password { get; set; } = "";
}

public sealed class CambiarClaveDto
{
    [Required, StringLength(200)] public string Actual { get; set; } = "";
    [Required, StringLength(200)] public string Nueva { get; set; } = "";
}

public sealed record UsuarioSesionDto(string Nombre, string Email, string Rol);

/// <summary>
/// Inicio y cierre de sesión (cookie HttpOnly + Secure + SameSite=Strict), configuración inicial
/// del primer administrador y cambio de la propia contraseña.
/// Contraseñas con PBKDF2; bloqueo de 15 min tras 5 intentos fallidos; 10 intentos/min por IP.
/// </summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(
    UsuarioRepository repo,
    IPasswordHasher<Usuario> hasher,
    CodigoConfiguracionInicial codigo,
    IConfiguration cfg,
    ILogger<AuthController> log) : ControllerBase
{
    private const string Generico = "Correo o contraseña incorrectos.";

    // Hash de una contraseña aleatoria: se verifica contra él cuando el correo no existe,
    // para que la respuesta tarde lo mismo y no revele qué correos están registrados.
    private static readonly string HashFicticio =
        new PasswordHasher<Usuario>().HashPassword(new Usuario(), Guid.NewGuid().ToString("N"));

    /// <summary>Estado público para la pantalla de login: configuración inicial pendiente, aviso de demostración y acceso demo.</summary>
    [AllowAnonymous]
    [HttpGet("config")]
    public async Task<IActionResult> Config()
    {
        var aj = await repo.AjustesAsync();
        var requiereConfiguracion = await repo.ContarAsync() == 0;
        object? demo = null;
        if (aj.TryGetValue("demo_email", out var de) && aj.TryGetValue("demo_password", out var dp))
        {
            var u = await repo.PorEmailAsync(de);
            if (u is { Activo: true, Rol: Roles.Demo }) demo = new { email = de, password = dp };
        }
        return Ok(new
        {
            requiereConfiguracion,
            modoDemostracion = ModoDemostracion(aj, cfg),
            demo,
        });
    }

    public static bool ModoDemostracion(IReadOnlyDictionary<string, string> aj, IConfiguration cfg) =>
        aj.TryGetValue("modo_demostracion", out var v) ? v == "true" : cfg.GetValue("Aplicacion:ModoDemostracion", true);

    /// <summary>Crea el primer administrador (sólo si no existe ningún usuario y con el código de los logs).</summary>
    [AllowAnonymous]
    [HttpPost("configuracion-inicial")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> ConfiguracionInicial([FromBody] ConfiguracionInicialDto dto)
    {
        if (await repo.ContarAsync() > 0)
            return Problema(StatusCodes.Status409Conflict, "La aplicación ya fue configurada. Inicie sesión.");
        if (!codigo.Verificar(dto.Codigo))
        {
            log.LogWarning("Código de configuración inicial incorrecto desde {Ip}", HttpContext.Connection.RemoteIpAddress);
            return Problema(StatusCodes.Status400BadRequest, "El código de configuración no es válido. Cópielo de los logs del servidor.");
        }
        if (Sesion.ValidarClave(dto.Password, dto.Email) is { } err)
            return Problema(StatusCodes.Status400BadRequest, err);

        var id = await repo.CrearPrimerAdministradorAsync(dto.Email, dto.Nombre, hasher.HashPassword(new Usuario(), dto.Password));
        if (id is null)
            return Problema(StatusCodes.Status409Conflict, "La aplicación ya fue configurada. Inicie sesión.");

        log.LogWarning("Primer administrador creado: usuario {Id}", id);
        var u = (await repo.PorIdAsync(id.Value))!;
        await repo.RegistrarAccesoAsync(u.UsuarioId);
        await Sesion.IniciarAsync(HttpContext, u, recordar: false);
        return Ok(new UsuarioSesionDto(u.Nombre, u.Email, u.Rol));
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginDto dto)
    {
        var u = await repo.PorEmailAsync(dto.Email);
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
        await Sesion.IniciarAsync(HttpContext, u, dto.Recordar);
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

    /// <summary>Cambia la propia contraseña (no disponible para la cuenta demo compartida).</summary>
    [HttpPost("cambiar-clave")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> CambiarClave([FromBody] CambiarClaveDto dto)
    {
        if (User.IsInRole(Roles.Demo))
            return Problema(StatusCodes.Status403Forbidden, "La cuenta de demostración no puede cambiar su contraseña.");
        var u = await repo.PorIdAsync(int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));
        if (u is null) return Unauthorized();
        if (hasher.VerifyHashedPassword(u, u.HashClave, dto.Actual) == PasswordVerificationResult.Failed)
            return Problema(StatusCodes.Status400BadRequest, "La contraseña actual no es correcta.");
        if (Sesion.ValidarClave(dto.Nueva, u.Email) is { } err)
            return Problema(StatusCodes.Status400BadRequest, err);

        u.Sello = await repo.CambiarClaveAsync(u.UsuarioId, hasher.HashPassword(u, dto.Nueva));
        // Las demás sesiones quedan cerradas (nuevo sello); ésta se renueva para no expulsar al usuario.
        await Sesion.IniciarAsync(HttpContext, u, recordar: false);
        return NoContent();
    }

    private ObjectResult Problema(int status, string detalle) =>
        Problem(detail: detalle, statusCode: status, title: status switch
        {
            401 => "No autorizado", 403 => "Prohibido", 409 => "Conflicto", 429 => "Acceso bloqueado", _ => "Solicitud inválida",
        });
}
