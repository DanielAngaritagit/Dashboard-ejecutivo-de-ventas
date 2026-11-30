using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace DashboardVentas.Api.Seguridad;

public static class Sesion
{
    /// <summary>Claim con el sello de seguridad del usuario: si cambia en la base, la sesión deja de ser válida.</summary>
    public const string ClaimSello = "sello";
    public const int LongitudMinimaClave = 10;

    public static async Task IniciarAsync(HttpContext ctx, Usuario u, bool recordar)
    {
        var identidad = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, u.UsuarioId.ToString()),
            new Claim(ClaimTypes.Name, u.Nombre),
            new Claim(ClaimTypes.Email, u.Email),
            new Claim(ClaimTypes.Role, u.Rol),
            new Claim(ClaimSello, u.Sello.ToString()),
        ], CookieAuthenticationDefaults.AuthenticationScheme);

        await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identidad),
            new AuthenticationProperties
            {
                IsPersistent = recordar,   // "Mantener la sesión": sobrevive a cerrar el navegador
                ExpiresUtc = DateTimeOffset.UtcNow.Add(recordar ? TimeSpan.FromDays(7) : TimeSpan.FromHours(8)),
                AllowRefresh = true,
            });
    }

    /// <summary>Devuelve un mensaje de error si la contraseña no cumple la política; null si es válida.</summary>
    public static string? ValidarClave(string? clave, string? email = null)
    {
        if (string.IsNullOrEmpty(clave) || clave.Length < LongitudMinimaClave)
            return $"La contraseña debe tener al menos {LongitudMinimaClave} caracteres.";
        if (clave.Length > 200)
            return "La contraseña es demasiado larga (máximo 200 caracteres).";
        if (!clave.Any(char.IsLetter) || !clave.Any(char.IsDigit))
            return "La contraseña debe combinar letras y números.";
        if (email is not null && clave.Contains(email.Split('@')[0], StringComparison.OrdinalIgnoreCase))
            return "La contraseña no debe contener el usuario del correo.";
        return null;
    }
}

/// <summary>
/// Código de un solo uso para crear el primer administrador. Se genera al arrancar y sólo se muestra
/// en los logs del servidor (Render → Logs), así nadie ajeno puede "reclamar" un despliegue nuevo.
/// </summary>
public sealed class CodigoConfiguracionInicial
{
    private const string Alfabeto = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
    public string Codigo { get; } = string.Join("-", Enumerable.Range(0, 3).Select(_ =>
        new string(Enumerable.Range(0, 4).Select(_ => Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)]).ToArray())));

    public bool Verificar(string? intento)
    {
        var a = Encoding.UTF8.GetBytes((intento ?? "").Trim().ToUpperInvariant());
        var b = Encoding.UTF8.GetBytes(Codigo);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
