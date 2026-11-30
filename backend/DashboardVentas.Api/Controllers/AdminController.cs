using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DashboardVentas.Api.Seguridad;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace DashboardVentas.Api.Controllers;

public sealed class CrearUsuarioDto
{
    [Required, StringLength(120, MinimumLength = 2)] public string Nombre { get; set; } = "";
    [Required, EmailAddress, StringLength(150)] public string Email { get; set; } = "";
    [Required] public string Rol { get; set; } = "";
    [Required, StringLength(200)] public string Password { get; set; } = "";
    /// <summary>Sólo para rol Demo: mostrar este correo y contraseña en la pantalla de login.</summary>
    public bool MostrarEnLogin { get; set; }
}

public sealed class EditarUsuarioDto
{
    [Required, StringLength(120, MinimumLength = 2)] public string Nombre { get; set; } = "";
    [Required] public string Rol { get; set; } = "";
    public bool Activo { get; set; }
}

public sealed class RestablecerClaveDto
{
    [Required, StringLength(200)] public string Password { get; set; } = "";
    public bool MostrarEnLogin { get; set; }
}

public sealed class AjustesDto
{
    public bool ModoDemostracion { get; set; }
    /// <summary>true = dejar de mostrar el acceso demo en el login.</summary>
    public bool OcultarAccesoDemo { get; set; }
}

public sealed record UsuarioAdminDto(int Id, string Nombre, string Email, string Rol, bool Activo, bool Bloqueado,
    DateTime? UltimoAcceso, DateTime Creado, bool AccesoDemoVisible);

/// <summary>Gestión de cuentas y ajustes. Sólo administradores.</summary>
[ApiController]
[Route("api/admin")]
[Produces("application/json")]
[Authorize(Roles = Roles.Administrador)]
public sealed class AdminController(UsuarioRepository repo, IPasswordHasher<Usuario> hasher, IConfiguration cfg, ILogger<AdminController> log)
    : ControllerBase
{
    private int MiId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("usuarios")]
    public async Task<IActionResult> Usuarios()
    {
        var demo = (await repo.AjustesAsync()).GetValueOrDefault("demo_email");
        var ahora = DateTime.UtcNow;
        return Ok((await repo.ListarAsync()).Select(u => new UsuarioAdminDto(
            u.UsuarioId, u.Nombre, u.Email, u.Rol, u.Activo, u.BloqueadoHasta > ahora,
            u.UltimoAcceso, u.Creado, demo is not null && string.Equals(demo, u.Email, StringComparison.OrdinalIgnoreCase))));
    }

    [HttpPost("usuarios")]
    public async Task<IActionResult> Crear([FromBody] CrearUsuarioDto dto)
    {
        if (!Roles.Todos.Contains(dto.Rol)) return Problema("Rol no válido.");
        if (Sesion.ValidarClave(dto.Password, dto.Email) is { } err) return Problema(err);
        if (dto.MostrarEnLogin && dto.Rol != Roles.Demo) return Problema("Sólo una cuenta con rol Demo puede mostrarse en el login.");

        var id = await repo.CrearAsync(dto.Email, dto.Nombre, hasher.HashPassword(new Usuario(), dto.Password), dto.Rol);
        if (id is null) return Problema("Ya existe una cuenta con ese correo.", StatusCodes.Status409Conflict);

        if (dto.MostrarEnLogin) await PublicarAccesoDemo(dto.Email, dto.Password);
        log.LogWarning("Usuario {Id} ({Rol}) creado por el administrador {Admin}", id, dto.Rol, MiId);
        return StatusCode(StatusCodes.Status201Created, new { id });
    }

    [HttpPut("usuarios/{id:int}")]
    public async Task<IActionResult> Editar(int id, [FromBody] EditarUsuarioDto dto)
    {
        if (!Roles.Todos.Contains(dto.Rol)) return Problema("Rol no válido.");
        var u = await repo.PorIdAsync(id);
        if (u is null) return NotFound();

        if (id == MiId && (dto.Rol != u.Rol || !dto.Activo))
            return Problema("No puede cambiar su propio rol ni desactivar su propia cuenta.");
        var dejaDeSerAdmin = u.Rol == Roles.Administrador && u.Activo && (dto.Rol != Roles.Administrador || !dto.Activo);
        if (dejaDeSerAdmin && await repo.ContarAdministradoresActivosAsync() <= 1)
            return Problema("Debe quedar al menos un administrador activo.");

        await repo.ActualizarAsync(id, dto.Nombre, dto.Rol, dto.Activo);
        if (dto.Rol != Roles.Demo || !dto.Activo) await RetirarAccesoDemoSi(u.Email);
        log.LogWarning("Usuario {Id} actualizado por el administrador {Admin} (rol {Rol}, activo {Activo})", id, MiId, dto.Rol, dto.Activo);
        return NoContent();
    }

    [HttpPost("usuarios/{id:int}/clave")]
    public async Task<IActionResult> RestablecerClave(int id, [FromBody] RestablecerClaveDto dto)
    {
        var u = await repo.PorIdAsync(id);
        if (u is null) return NotFound();
        if (Sesion.ValidarClave(dto.Password, u.Email) is { } err) return Problema(err);
        if (dto.MostrarEnLogin && u.Rol != Roles.Demo) return Problema("Sólo una cuenta con rol Demo puede mostrarse en el login.");

        await repo.CambiarClaveAsync(id, hasher.HashPassword(u, dto.Password));   // cierra sus sesiones abiertas
        var aj = await repo.AjustesAsync();
        var eraVisible = string.Equals(aj.GetValueOrDefault("demo_email"), u.Email, StringComparison.OrdinalIgnoreCase);
        if (dto.MostrarEnLogin || eraVisible) await PublicarAccesoDemo(u.Email, dto.Password);
        log.LogWarning("Contraseña del usuario {Id} restablecida por el administrador {Admin}", id, MiId);
        return NoContent();
    }

    [HttpGet("ajustes")]
    public async Task<IActionResult> Ajustes()
    {
        var aj = await repo.AjustesAsync();
        return Ok(new { modoDemostracion = AuthController.ModoDemostracion(aj, cfg), accesoDemo = aj.GetValueOrDefault("demo_email") });
    }

    [HttpPut("ajustes")]
    public async Task<IActionResult> GuardarAjustes([FromBody] AjustesDto dto)
    {
        await repo.GuardarAjusteAsync("modo_demostracion", dto.ModoDemostracion ? "true" : "false");
        if (dto.OcultarAccesoDemo)
        {
            await repo.GuardarAjusteAsync("demo_email", null);
            await repo.GuardarAjusteAsync("demo_password", null);
        }
        return NoContent();
    }

    // El acceso demo se muestra públicamente a propósito (para que compradores prueben el producto):
    // por eso su contraseña se guarda aparte, legible, y sólo se permite para cuentas de rol Demo.
    private async Task PublicarAccesoDemo(string email, string password)
    {
        await repo.GuardarAjusteAsync("demo_email", email.Trim().ToLowerInvariant());
        await repo.GuardarAjusteAsync("demo_password", password);
    }

    private async Task RetirarAccesoDemoSi(string email)
    {
        var aj = await repo.AjustesAsync();
        if (string.Equals(aj.GetValueOrDefault("demo_email"), email, StringComparison.OrdinalIgnoreCase))
        {
            await repo.GuardarAjusteAsync("demo_email", null);
            await repo.GuardarAjusteAsync("demo_password", null);
        }
    }

    private ObjectResult Problema(string detalle, int status = StatusCodes.Status400BadRequest) =>
        Problem(detail: detalle, statusCode: status, title: status == 409 ? "Conflicto" : "Solicitud inválida");
}
