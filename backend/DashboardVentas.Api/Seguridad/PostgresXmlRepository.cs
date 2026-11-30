using System.Xml.Linq;
using Dapper;
using DashboardVentas.Api.Data;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace DashboardVentas.Api.Seguridad;

/// <summary>
/// Guarda las llaves de Data Protection (con las que se cifran las cookies de sesión) en PostgreSQL.
/// Sin esto, cada reinicio del contenedor en Render generaría llaves nuevas y cerraría todas las sesiones.
/// </summary>
public sealed class PostgresXmlRepository(DbConnectionFactory db) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var cn = db.Crear();
        return cn.Query<string>("SELECT xml FROM seguridad.llave_proteccion")
                 .Select(XElement.Parse)
                 .ToList();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var cn = db.Crear();
        cn.Execute("""
            INSERT INTO seguridad.llave_proteccion (nombre, xml) VALUES (@nombre, @xml)
            ON CONFLICT (nombre) DO UPDATE SET xml = EXCLUDED.xml
            """, new { nombre = friendlyName, xml = element.ToString(SaveOptions.DisableFormatting) });
    }
}
