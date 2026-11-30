/* =====================================================================
   Dashboard Ejecutivo de Ventas — Esquema SQL Server (2019+ / Azure SQL)
   - Fechas almacenadas en UTC (FechaUtc) + columna calculada en hora Colombia
     (UTC-5 fijo: Colombia no tiene horario de verano) → indexable y determinista.
   - Los datos personales del cliente (PII) viven en un esquema separado [pii]
     al que la API NO tiene acceso. La API sólo lee la vista ventas.vw_LineaVenta,
     que no expone nombre, documento, correo ni teléfono (Ley 1581 de 2012).
   ===================================================================== */
SET NOCOUNT ON;
GO
IF DB_ID('DashboardVentas') IS NULL CREATE DATABASE DashboardVentas COLLATE Modern_Spanish_CI_AS;
GO
USE DashboardVentas;
GO
IF SCHEMA_ID('ventas') IS NULL EXEC('CREATE SCHEMA ventas');
IF SCHEMA_ID('pii')    IS NULL EXEC('CREATE SCHEMA pii');
GO

/* ---------- Dimensiones ---------- */
CREATE TABLE ventas.Ciudad (
    CiudadId      INT IDENTITY PRIMARY KEY,
    CodigoDane    CHAR(5)       NOT NULL UNIQUE,      -- DIVIPOLA
    Nombre        NVARCHAR(80)  NOT NULL,
    Departamento  NVARCHAR(80)  NOT NULL
);

CREATE TABLE ventas.Categoria (
    CategoriaId   INT IDENTITY PRIMARY KEY,
    Nombre        NVARCHAR(80)  NOT NULL UNIQUE
);

CREATE TABLE ventas.Producto (
    ProductoId    INT IDENTITY PRIMARY KEY,
    Sku           VARCHAR(30)   NOT NULL UNIQUE,
    Nombre        NVARCHAR(120) NOT NULL,
    CategoriaId   INT           NOT NULL REFERENCES ventas.Categoria(CategoriaId),
    PrecioLista   DECIMAL(18,2) NOT NULL,             -- COP sin IVA
    CostoUnitario DECIMAL(18,2) NOT NULL,
    TasaIva       DECIMAL(5,4)  NOT NULL CONSTRAINT CK_Producto_Iva CHECK (TasaIva IN (0, 0.05, 0.19))
);

CREATE TABLE ventas.MetodoPago (
    MetodoPagoId  TINYINT PRIMARY KEY,
    Nombre        NVARCHAR(30) NOT NULL UNIQUE        -- Efectivo, PSE, Tarjeta, Transferencia
);

CREATE TABLE ventas.Segmento (
    SegmentoId    TINYINT PRIMARY KEY,
    Nombre        NVARCHAR(40) NOT NULL UNIQUE
);

/* Cliente analítico: SIN datos personales */
CREATE TABLE ventas.Cliente (
    ClienteId     INT IDENTITY PRIMARY KEY,
    SegmentoId    TINYINT NOT NULL REFERENCES ventas.Segmento(SegmentoId),
    CiudadId      INT     NOT NULL REFERENCES ventas.Ciudad(CiudadId),
    FechaAltaUtc  DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME()
);

/* Datos personales: acceso restringido (rol de CRM / facturación, nunca la API de BI) */
CREATE TABLE pii.ClienteDatos (
    ClienteId          INT PRIMARY KEY REFERENCES ventas.Cliente(ClienteId),
    TipoDocumento      VARCHAR(5)    NOT NULL,          -- CC, CE, NIT, PPT, PA
    NumeroDocumento    VARCHAR(20)   NOT NULL,
    NombreRazonSocial  NVARCHAR(150) NOT NULL,
    Email              NVARCHAR(150) NULL,
    Telefono           VARCHAR(20)   NULL,
    AutorizaTratamiento BIT          NOT NULL,          -- Ley 1581 art. 9
    FechaAutorizacionUtc DATETIME2(0) NOT NULL
);

/* ---------- Hechos ---------- */
CREATE TABLE ventas.Pedido (
    PedidoId      BIGINT IDENTITY(100000,1) PRIMARY KEY,
    ClienteId     INT     NOT NULL REFERENCES ventas.Cliente(ClienteId),
    CiudadId      INT     NOT NULL REFERENCES ventas.Ciudad(CiudadId),       -- ciudad de entrega
    MetodoPagoId  TINYINT NOT NULL REFERENCES ventas.MetodoPago(MetodoPagoId),
    Estado        VARCHAR(12) NOT NULL CONSTRAINT CK_Pedido_Estado CHECK (Estado IN ('PAGADO','ANULADO','PENDIENTE')),
    FechaUtc      DATETIME2(0) NOT NULL,
    -- Hora Colombia (UTC-5). PERSISTED + determinista → se puede indexar.
    FechaCo       AS DATEADD(HOUR, -5, FechaUtc) PERSISTED
);

CREATE TABLE ventas.PedidoDetalle (
    PedidoId       BIGINT  NOT NULL REFERENCES ventas.Pedido(PedidoId),
    Linea          SMALLINT NOT NULL,
    ProductoId     INT     NOT NULL REFERENCES ventas.Producto(ProductoId),
    Cantidad       INT     NOT NULL CHECK (Cantidad > 0),
    PrecioUnitario DECIMAL(18,2) NOT NULL,   -- COP sin IVA, después de descuentos
    CostoUnitario  DECIMAL(18,2) NOT NULL,   -- costo al momento de la venta
    TasaIva        DECIMAL(5,4)  NOT NULL,
    CONSTRAINT PK_PedidoDetalle PRIMARY KEY (PedidoId, Linea)
);
GO

/* ---------- Índices para las agregaciones del tablero ---------- */
CREATE INDEX IX_Pedido_FechaCo ON ventas.Pedido (FechaCo, Estado)
    INCLUDE (ClienteId, CiudadId, MetodoPagoId);
CREATE INDEX IX_PedidoDetalle_Producto ON ventas.PedidoDetalle (ProductoId)
    INCLUDE (Cantidad, PrecioUnitario, CostoUnitario, TasaIva);
GO
/* En volúmenes grandes (>10M líneas) considerar un índice columnstore:
   CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_PedidoDetalle ON ventas.PedidoDetalle
     (PedidoId, ProductoId, Cantidad, PrecioUnitario, CostoUnitario, TasaIva); */

/* ---------- Vista analítica (única superficie expuesta a la API) ---------- */
CREATE OR ALTER VIEW ventas.vw_LineaVenta
AS
SELECT  p.PedidoId,
        p.ClienteId,                      -- id interno; la API lo seudonimiza con HMAC antes de responder
        p.FechaCo,
        CAST(p.FechaCo AS DATE) AS DiaCo,
        d.Cantidad,
        d.PrecioUnitario,
        d.CostoUnitario,
        d.TasaIva,
        pr.Nombre      AS Producto,
        cat.Nombre     AS Categoria,
        ci.Departamento,
        ci.Nombre      AS Ciudad,
        sg.Nombre      AS Segmento,
        mp.Nombre      AS MetodoPago
FROM ventas.Pedido p
JOIN ventas.PedidoDetalle d ON d.PedidoId    = p.PedidoId
JOIN ventas.Producto     pr ON pr.ProductoId = d.ProductoId
JOIN ventas.Categoria   cat ON cat.CategoriaId = pr.CategoriaId
JOIN ventas.Ciudad       ci ON ci.CiudadId   = p.CiudadId
JOIN ventas.Cliente      cl ON cl.ClienteId  = p.ClienteId
JOIN ventas.Segmento     sg ON sg.SegmentoId = cl.SegmentoId
JOIN ventas.MetodoPago   mp ON mp.MetodoPagoId = p.MetodoPagoId
WHERE p.Estado = 'PAGADO';
GO

/* ---------- Usuario de mínimo privilegio para la API ---------- */
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'rol_api_bi')
    CREATE ROLE rol_api_bi;
GRANT SELECT ON ventas.vw_LineaVenta TO rol_api_bi;
GRANT SELECT ON ventas.Categoria     TO rol_api_bi;
GRANT SELECT ON ventas.Ciudad        TO rol_api_bi;
GRANT SELECT ON ventas.Segmento      TO rol_api_bi;
GRANT SELECT ON ventas.MetodoPago    TO rol_api_bi;
DENY  SELECT ON SCHEMA::pii          TO rol_api_bi;
GO
/* Crear el login (ajuste la contraseña o use autenticación integrada / Managed Identity):
   CREATE LOGIN api_dashboard WITH PASSWORD = '<<contraseña segura>>';
   CREATE USER  api_dashboard FOR LOGIN api_dashboard;
   ALTER ROLE   rol_api_bi ADD MEMBER api_dashboard;                                  */
