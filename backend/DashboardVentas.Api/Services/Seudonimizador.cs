using System.Security.Cryptography;
using System.Text;

namespace DashboardVentas.Api.Services;

/// <summary>
/// Seudonimización de clientes (Ley 1581 de 2012 — principio de seguridad y circulación restringida).
/// HMAC-SHA256 con clave secreta: el mismo cliente siempre produce el mismo seudónimo
/// (permite análisis de recurrencia) pero no es reversible sin la clave, que nunca sale del servidor.
/// </summary>
public sealed class Seudonimizador
{
    private readonly byte[] _clave;

    public Seudonimizador(IConfiguration config, IHostEnvironment env, ILogger<Seudonimizador> log)
    {
        var clave = config["Seudonimizacion:ClaveHmac"];
        if (string.IsNullOrWhiteSpace(clave))
        {
            if (!env.IsDevelopment())
                throw new InvalidOperationException(
                    "Falta 'Seudonimizacion:ClaveHmac'. Configúrela como secreto (variable de entorno Seudonimizacion__ClaveHmac).");
            log.LogWarning("Seudonimizacion:ClaveHmac no configurada: se usa una clave aleatoria por ejecución (sólo desarrollo).");
            _clave = RandomNumberGenerator.GetBytes(32);
        }
        else
        {
            _clave = Encoding.UTF8.GetBytes(clave);
            if (_clave.Length < 32) throw new InvalidOperationException("La clave HMAC debe tener al menos 32 bytes.");
        }
    }

    /// <summary>Ej.: 1234 → "CLI-9F3A12C04B7E" (48 bits: colisiones despreciables hasta millones de clientes).</summary>
    public string Cliente(int clienteId)
    {
        Span<byte> hash = stackalloc byte[32];
        HMACSHA256.HashData(_clave, Encoding.UTF8.GetBytes($"cliente:{clienteId}"), hash);
        return "CLI-" + Convert.ToHexString(hash[..6]);
    }
}
