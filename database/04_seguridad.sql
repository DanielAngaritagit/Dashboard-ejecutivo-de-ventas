/* =====================================================================
   Seguridad: usuarios del tablero y llaves de cifrado de las cookies de sesión.
   Idempotente: la API lo ejecuta en CADA arranque (también sobre una base que ya
   tenía datos), así una base existente en Neon recibe estas tablas sin pasos manuales.
   ===================================================================== */

CREATE SCHEMA IF NOT EXISTS seguridad;

CREATE TABLE IF NOT EXISTS seguridad.usuario (
    usuario_id        integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    email             varchar(150) NOT NULL,
    nombre            varchar(120) NOT NULL,
    hash_clave        text         NOT NULL,      -- PBKDF2 (ASP.NET Core Identity), nunca la contraseña
    rol               varchar(20)  NOT NULL CHECK (rol IN ('Administrador', 'Gerente', 'Demo')),
    activo            boolean      NOT NULL DEFAULT true,
    intentos_fallidos smallint     NOT NULL DEFAULT 0,
    bloqueado_hasta   timestamptz,
    ultimo_acceso     timestamptz,
    creado            timestamptz  NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_usuario_email ON seguridad.usuario (lower(email));

-- Llaves de ASP.NET Core Data Protection: persistirlas evita que todas las sesiones
-- se cierren cada vez que Render reinicia o "despierta" el servicio.
CREATE TABLE IF NOT EXISTS seguridad.llave_proteccion (
    nombre varchar(200) PRIMARY KEY,
    xml    text         NOT NULL,
    creado timestamptz  NOT NULL DEFAULT now()
);
