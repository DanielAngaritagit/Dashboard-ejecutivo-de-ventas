/* =====================================================================
   OPCIONAL (recomendado en producción): usuario de mínimo privilegio para la API.
   Ejecutar UNA vez en el SQL Editor de Neon, después del primer arranque de la API
   (que crea todas las tablas con el usuario dueño), cambiando la contraseña.
   Luego usar este usuario en la cadena de conexión de Render.
   ===================================================================== */

CREATE ROLE api_dashboard LOGIN PASSWORD 'CAMBIE-ESTA-CONTRASEÑA-larga-y-aleatoria';

-- Lectura de la vista analítica y catálogos
GRANT USAGE  ON SCHEMA ventas TO api_dashboard;
GRANT SELECT ON ventas.vw_linea_venta, ventas.categoria, ventas.ciudad,
                ventas.segmento, ventas.metodo_pago TO api_dashboard;

-- Inicio de sesión: leer usuarios, registrar intentos/accesos y crear cuentas iniciales;
-- guardar las llaves que cifran las cookies de sesión.
GRANT USAGE ON SCHEMA seguridad TO api_dashboard;
GRANT SELECT, INSERT, UPDATE ON seguridad.usuario, seguridad.llave_proteccion TO api_dashboard;

-- Sin acceso a los datos personales de clientes (Ley 1581): ni al esquema pii ni a las tablas base.
REVOKE ALL ON SCHEMA pii FROM api_dashboard;
