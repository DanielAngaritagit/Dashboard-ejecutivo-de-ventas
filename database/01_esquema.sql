/* =====================================================================
   Dashboard Ejecutivo de Ventas — Esquema PostgreSQL 15+ (probado para Neon)
   - Fechas en UTC (fecha_utc) + columna GENERADA en hora de Colombia
     (UTC-5 fijo: Colombia no tiene horario de verano) → indexable.
   - Los datos personales (PII) viven en el esquema "pii". La API sólo
     necesita leer la vista ventas.vw_linea_venta, que no expone nombre,
     documento, correo ni teléfono (Ley 1581 de 2012).
   - La API ejecuta este script sola al arrancar si la base está vacía
     (BaseDatos__InicializarSiVacia=true). También se puede correr a mano:
       psql "<cadena de Neon>" -f database/01_esquema.sql
   ===================================================================== */

CREATE SCHEMA IF NOT EXISTS ventas;
CREATE SCHEMA IF NOT EXISTS pii;

/* ---------- Dimensiones ---------- */
CREATE TABLE IF NOT EXISTS ventas.ciudad (
    ciudad_id     integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    codigo_dane   char(5)      NOT NULL UNIQUE,          -- DIVIPOLA
    nombre        varchar(80)  NOT NULL,
    departamento  varchar(80)  NOT NULL
);

CREATE TABLE IF NOT EXISTS ventas.categoria (
    categoria_id  integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nombre        varchar(80) NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS ventas.producto (
    producto_id    integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    sku            varchar(30)   NOT NULL UNIQUE,
    nombre         varchar(120)  NOT NULL,
    categoria_id   integer       NOT NULL REFERENCES ventas.categoria (categoria_id),
    precio_lista   numeric(18,2) NOT NULL,              -- COP sin IVA
    costo_unitario numeric(18,2) NOT NULL,
    tasa_iva       numeric(5,4)  NOT NULL CHECK (tasa_iva IN (0, 0.05, 0.19))
);

CREATE TABLE IF NOT EXISTS ventas.metodo_pago (
    metodo_pago_id smallint PRIMARY KEY,
    nombre         varchar(30) NOT NULL UNIQUE          -- Efectivo, PSE, Tarjeta, Transferencia
);

CREATE TABLE IF NOT EXISTS ventas.segmento (
    segmento_id smallint PRIMARY KEY,
    nombre      varchar(40) NOT NULL UNIQUE
);

/* Cliente analítico: SIN datos personales */
CREATE TABLE IF NOT EXISTS ventas.cliente (
    cliente_id     integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    segmento_id    smallint  NOT NULL REFERENCES ventas.segmento (segmento_id),
    ciudad_id      integer   NOT NULL REFERENCES ventas.ciudad (ciudad_id),
    fecha_alta_utc timestamp NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);

/* Datos personales: acceso restringido (CRM / facturación), nunca la API de BI */
CREATE TABLE IF NOT EXISTS pii.cliente_datos (
    cliente_id             integer PRIMARY KEY REFERENCES ventas.cliente (cliente_id),
    tipo_documento         varchar(5)   NOT NULL,       -- CC, CE, NIT, PPT, PA
    numero_documento       varchar(20)  NOT NULL,
    nombre_razon_social    varchar(150) NOT NULL,
    email                  varchar(150),
    telefono               varchar(20),
    autoriza_tratamiento   boolean      NOT NULL,       -- Ley 1581, art. 9
    fecha_autorizacion_utc timestamp    NOT NULL
);

/* ---------- Hechos ---------- */
CREATE TABLE IF NOT EXISTS ventas.pedido (
    pedido_id      bigint GENERATED ALWAYS AS IDENTITY (START WITH 100000) PRIMARY KEY,
    cliente_id     integer  NOT NULL REFERENCES ventas.cliente (cliente_id),
    ciudad_id      integer  NOT NULL REFERENCES ventas.ciudad (ciudad_id),   -- ciudad de entrega
    metodo_pago_id smallint NOT NULL REFERENCES ventas.metodo_pago (metodo_pago_id),
    estado         varchar(12) NOT NULL CHECK (estado IN ('PAGADO', 'ANULADO', 'PENDIENTE')),
    fecha_utc      timestamp   NOT NULL,
    -- Hora de Colombia (UTC-5), calculada y guardada por PostgreSQL → se puede indexar
    fecha_co       timestamp GENERATED ALWAYS AS (fecha_utc - interval '5 hours') STORED
);

CREATE TABLE IF NOT EXISTS ventas.pedido_detalle (
    pedido_id       bigint        NOT NULL REFERENCES ventas.pedido (pedido_id),
    linea           smallint      NOT NULL,
    producto_id     integer       NOT NULL REFERENCES ventas.producto (producto_id),
    cantidad        integer       NOT NULL CHECK (cantidad > 0),
    precio_unitario numeric(18,2) NOT NULL,   -- COP sin IVA, después de descuentos
    costo_unitario  numeric(18,2) NOT NULL,   -- costo al momento de la venta
    tasa_iva        numeric(5,4)  NOT NULL,
    PRIMARY KEY (pedido_id, linea)
);

/* ---------- Índices para las agregaciones del tablero ---------- */
CREATE INDEX IF NOT EXISTS ix_pedido_fecha_co ON ventas.pedido (fecha_co)
    INCLUDE (cliente_id, ciudad_id, metodo_pago_id) WHERE estado = 'PAGADO';
CREATE INDEX IF NOT EXISTS ix_pedido_detalle_producto ON ventas.pedido_detalle (producto_id);

/* ---------- Vista analítica (única superficie que la API necesita) ---------- */
CREATE OR REPLACE VIEW ventas.vw_linea_venta AS
SELECT  p.pedido_id,
        p.cliente_id,                 -- id interno; la API lo seudonimiza con HMAC antes de responder
        p.fecha_co,
        d.cantidad,
        d.precio_unitario,
        d.costo_unitario,
        d.tasa_iva,
        pr.nombre   AS producto,
        cat.nombre  AS categoria,
        ci.departamento,
        ci.nombre   AS ciudad,
        sg.nombre   AS segmento,
        mp.nombre   AS metodo_pago
FROM ventas.pedido p
JOIN ventas.pedido_detalle d ON d.pedido_id    = p.pedido_id
JOIN ventas.producto      pr ON pr.producto_id = d.producto_id
JOIN ventas.categoria    cat ON cat.categoria_id = pr.categoria_id
JOIN ventas.ciudad        ci ON ci.ciudad_id   = p.ciudad_id
JOIN ventas.cliente       cl ON cl.cliente_id  = p.cliente_id
JOIN ventas.segmento      sg ON sg.segmento_id = cl.segmento_id
JOIN ventas.metodo_pago   mp ON mp.metodo_pago_id = p.metodo_pago_id
WHERE p.estado = 'PAGADO';
