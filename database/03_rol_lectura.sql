/* =====================================================================
   OPCIONAL (recomendado en producción): usuario de mínimo privilegio para la API.
   Ejecutar UNA vez en el SQL Editor de Neon, después de que existan las tablas,
   cambiando la contraseña. Luego usar este usuario en la cadena de conexión de Render
   y poner BaseDatos__InicializarSiVacia=false (este rol no puede crear tablas).
   ===================================================================== */

CREATE ROLE api_dashboard LOGIN PASSWORD 'CAMBIE-ESTA-CONTRASEÑA-larga-y-aleatoria';

GRANT USAGE  ON SCHEMA ventas TO api_dashboard;
GRANT SELECT ON ventas.vw_linea_venta, ventas.categoria, ventas.ciudad,
                ventas.segmento, ventas.metodo_pago TO api_dashboard;

-- Sin acceso a los datos personales (Ley 1581): ni al esquema pii ni a las tablas base.
REVOKE ALL ON SCHEMA pii FROM api_dashboard;
