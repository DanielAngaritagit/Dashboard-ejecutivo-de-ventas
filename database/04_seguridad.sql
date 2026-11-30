/* =====================================================================
   Seguridad: usuarios del tablero, ajustes de la aplicación y llaves de
   cifrado de las cookies de sesión.
   Idempotente: la API lo ejecuta en CADA arranque (también sobre una base que ya
   tenía datos), así una base existente en Neon recibe estos cambios sin pasos manuales.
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

-- Sello de seguridad: cambia al modificar contraseña, rol o estado → invalida las sesiones abiertas.
ALTER TABLE seguridad.usuario ADD COLUMN IF NOT EXISTS sello uuid NOT NULL DEFAULT gen_random_uuid();

-- Ajustes de la aplicación editables desde la página de Administración
-- (modo_demostracion, demo_email, demo_password).
CREATE TABLE IF NOT EXISTS seguridad.ajuste (
    clave       varchar(50) PRIMARY KEY,
    valor       text        NOT NULL,
    actualizado timestamptz NOT NULL DEFAULT now()
);

-- Llaves de ASP.NET Core Data Protection: persistirlas evita que todas las sesiones
-- se cierren cada vez que Render reinicia o "despierta" el servicio.
CREATE TABLE IF NOT EXISTS seguridad.llave_proteccion (
    nombre varchar(200) PRIMARY KEY,
    xml    text         NOT NULL,
    creado timestamptz  NOT NULL DEFAULT now()
);
