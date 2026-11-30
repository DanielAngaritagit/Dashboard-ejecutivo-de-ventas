/* =====================================================================
   Datos de demostración (sintéticos) — ~3 años de pedidos.
   No contiene datos personales reales.
   ===================================================================== */
USE DashboardVentas;
SET NOCOUNT ON;
GO

INSERT ventas.MetodoPago (MetodoPagoId, Nombre) VALUES (1,N'Efectivo'),(2,N'PSE'),(3,N'Tarjeta'),(4,N'Transferencia');
INSERT ventas.Segmento   (SegmentoId, Nombre)   VALUES (1,N'Persona natural'),(2,N'Pyme'),(3,N'Corporativo'),(4,N'Gobierno');

INSERT ventas.Ciudad (CodigoDane, Nombre, Departamento) VALUES
('11001',N'Bogotá',N'Bogotá D.C.'),
('05001',N'Medellín',N'Antioquia'),('05266',N'Envigado',N'Antioquia'),('05615',N'Rionegro',N'Antioquia'),
('76001',N'Cali',N'Valle del Cauca'),('76520',N'Palmira',N'Valle del Cauca'),('76109',N'Buenaventura',N'Valle del Cauca'),
('08001',N'Barranquilla',N'Atlántico'),('08758',N'Soledad',N'Atlántico'),
('68001',N'Bucaramanga',N'Santander'),('68276',N'Floridablanca',N'Santander'),
('13001',N'Cartagena',N'Bolívar'),
('25754',N'Soacha',N'Cundinamarca'),('25175',N'Chía',N'Cundinamarca'),('25899',N'Zipaquirá',N'Cundinamarca'),
('54001',N'Cúcuta',N'Norte de Santander'),
('66001',N'Pereira',N'Risaralda'),('66170',N'Dosquebradas',N'Risaralda'),
('17001',N'Manizales',N'Caldas'),
('73001',N'Ibagué',N'Tolima');

INSERT ventas.Categoria (Nombre) VALUES (N'Tecnología'),(N'Hogar y oficina'),(N'Alimentos'),(N'Salud y belleza'),(N'Moda');

INSERT ventas.Producto (Sku, Nombre, CategoriaId, PrecioLista, CostoUnitario, TasaIva)
SELECT v.Sku, v.Nombre, c.CategoriaId, v.Precio, ROUND(v.Precio * v.K, 0), v.Iva
FROM (VALUES
 ('TEC-001',N'Portátil Pro 14"',N'Tecnología',3899000,.78,.19),
 ('TEC-002',N'Smartphone X5 128GB',N'Tecnología',1499000,.74,.19),
 ('TEC-003',N'Audífonos inalámbricos',N'Tecnología',289000,.55,.19),
 ('TEC-004',N'Monitor 27" QHD',N'Tecnología',1199000,.72,.19),
 ('HOG-001',N'Silla ergonómica',N'Hogar y oficina',849000,.58,.19),
 ('HOG-002',N'Escritorio elevable',N'Hogar y oficina',1650000,.62,.19),
 ('HOG-003',N'Cafetera espresso',N'Hogar y oficina',529000,.60,.19),
 ('ALI-001',N'Café de origen 500 g',N'Alimentos',38000,.45,.05),
 ('ALI-002',N'Panela orgánica x 6',N'Alimentos',21000,.50,0),
 ('ALI-003',N'Cacao premium 250 g',N'Alimentos',29500,.48,.05),
 ('SAL-001',N'Kit de cuidado facial',N'Salud y belleza',149000,.40,.19),
 ('SAL-002',N'Protector solar FPS 50',N'Salud y belleza',68000,.42,.19),
 ('MOD-001',N'Tenis running',N'Moda',389000,.52,.19),
 ('MOD-002',N'Chaqueta impermeable',N'Moda',259000,.50,.19)
) v(Sku,Nombre,Cat,Precio,K,Iva)
JOIN ventas.Categoria c ON c.Nombre = v.Cat;
GO

/* Tabla de números auxiliar */
DROP TABLE IF EXISTS #N;
SELECT TOP (20000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
INTO #N FROM sys.all_objects a CROSS JOIN sys.all_objects b;

/* 900 clientes */
INSERT ventas.Cliente (SegmentoId, CiudadId, FechaAltaUtc)
SELECT CASE WHEN r < 55 THEN 1 WHEN r < 85 THEN 2 WHEN r < 95 THEN 3 ELSE 4 END,
       1 + ABS(CHECKSUM(NEWID())) % (SELECT COUNT(*) FROM ventas.Ciudad),
       DATEADD(DAY, -ABS(CHECKSUM(NEWID())) % 1100, SYSUTCDATETIME())
FROM (SELECT n, ABS(CHECKSUM(NEWID())) % 100 AS r FROM #N WHERE n <= 900) x;

/* ~9.000 pedidos en los últimos 1.100 días, con estacionalidad de diciembre */
DECLARE @clientes INT = (SELECT COUNT(*) FROM ventas.Cliente);
INSERT ventas.Pedido (ClienteId, CiudadId, MetodoPagoId, Estado, FechaUtc)
SELECT c.ClienteId, c.CiudadId,
       CASE WHEN m < 34 THEN 2 WHEN m < 64 THEN 3 WHEN m < 82 THEN 1 ELSE 4 END,
       CASE WHEN ABS(CHECKSUM(NEWID())) % 100 < 3 THEN 'ANULADO' ELSE 'PAGADO' END,
       x.FechaUtc
FROM (
    SELECT 1 + ABS(CHECKSUM(NEWID())) % @clientes AS ClienteId,
           ABS(CHECKSUM(NEWID())) % 100 AS m,
           DATEADD(MINUTE, 12*60 + ABS(CHECKSUM(NEWID())) % (14*60),       -- 07:00–21:00 COT = 12:00–02:00 UTC
                   CAST(CAST(DATEADD(DAY, -ABS(CHECKSUM(NEWID())) % 1100, SYSUTCDATETIME()) AS DATE) AS DATETIME2(0))) AS FechaUtc
    FROM #N WHERE n <= 9000
) x
JOIN ventas.Cliente c ON c.ClienteId = x.ClienteId
WHERE MONTH(x.FechaUtc) = 12 OR ABS(CHECKSUM(NEWID())) % 100 < 80;   -- diciembre pesa más

/* 1 a 3 líneas por pedido */
INSERT ventas.PedidoDetalle (PedidoId, Linea, ProductoId, Cantidad, PrecioUnitario, CostoUnitario, TasaIva)
SELECT p.PedidoId, l.n, pr.ProductoId,
       CASE WHEN pr.PrecioLista > 1000000 THEN 1 ELSE 1 + ABS(CHECKSUM(NEWID())) % 6 END,
       pr.PrecioLista, pr.CostoUnitario, pr.TasaIva
FROM ventas.Pedido p
CROSS APPLY (SELECT n FROM #N WHERE n <= 1 + ABS(CHECKSUM(p.PedidoId, NEWID())) % 3) l
CROSS APPLY (SELECT TOP 1 * FROM ventas.Producto ORDER BY CHECKSUM(NEWID(), p.PedidoId, l.n)) pr;
GO

SELECT COUNT(*) AS Pedidos FROM ventas.Pedido;
SELECT COUNT(*) AS Lineas  FROM ventas.PedidoDetalle;
