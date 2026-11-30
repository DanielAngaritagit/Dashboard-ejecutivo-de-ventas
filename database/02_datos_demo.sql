/* =====================================================================
   Datos de demostración (sintéticos, PostgreSQL) — ~3 años de pedidos.
   No contiene datos personales reales. Se ejecuta sobre una base recién creada.
   ===================================================================== */

INSERT INTO ventas.metodo_pago (metodo_pago_id, nombre) VALUES
    (1, 'Efectivo'), (2, 'PSE'), (3, 'Tarjeta'), (4, 'Transferencia');

INSERT INTO ventas.segmento (segmento_id, nombre) VALUES
    (1, 'Persona natural'), (2, 'Pyme'), (3, 'Corporativo'), (4, 'Gobierno');

INSERT INTO ventas.ciudad (codigo_dane, nombre, departamento) VALUES
    ('11001', 'Bogotá', 'Bogotá D.C.'),
    ('05001', 'Medellín', 'Antioquia'), ('05266', 'Envigado', 'Antioquia'), ('05615', 'Rionegro', 'Antioquia'),
    ('76001', 'Cali', 'Valle del Cauca'), ('76520', 'Palmira', 'Valle del Cauca'), ('76109', 'Buenaventura', 'Valle del Cauca'),
    ('08001', 'Barranquilla', 'Atlántico'), ('08758', 'Soledad', 'Atlántico'),
    ('68001', 'Bucaramanga', 'Santander'), ('68276', 'Floridablanca', 'Santander'),
    ('13001', 'Cartagena', 'Bolívar'),
    ('25754', 'Soacha', 'Cundinamarca'), ('25175', 'Chía', 'Cundinamarca'), ('25899', 'Zipaquirá', 'Cundinamarca'),
    ('54001', 'Cúcuta', 'Norte de Santander'),
    ('66001', 'Pereira', 'Risaralda'), ('66170', 'Dosquebradas', 'Risaralda'),
    ('17001', 'Manizales', 'Caldas'),
    ('73001', 'Ibagué', 'Tolima');

INSERT INTO ventas.categoria (nombre) VALUES
    ('Tecnología'), ('Hogar y oficina'), ('Alimentos'), ('Salud y belleza'), ('Moda');

INSERT INTO ventas.producto (sku, nombre, categoria_id, precio_lista, costo_unitario, tasa_iva)
SELECT v.sku, v.nombre, c.categoria_id, v.precio, round(v.precio * v.k), v.iva
FROM (VALUES
    ('TEC-001', 'Portátil Pro 14"',        'Tecnología',      3899000, .78, .19),
    ('TEC-002', 'Smartphone X5 128GB',     'Tecnología',      1499000, .74, .19),
    ('TEC-003', 'Audífonos inalámbricos',  'Tecnología',       289000, .55, .19),
    ('TEC-004', 'Monitor 27" QHD',         'Tecnología',      1199000, .72, .19),
    ('HOG-001', 'Silla ergonómica',        'Hogar y oficina',  849000, .58, .19),
    ('HOG-002', 'Escritorio elevable',     'Hogar y oficina', 1650000, .62, .19),
    ('HOG-003', 'Cafetera espresso',       'Hogar y oficina',  529000, .60, .19),
    ('ALI-001', 'Café de origen 500 g',    'Alimentos',         38000, .45, .05),
    ('ALI-002', 'Panela orgánica x 6',     'Alimentos',         21000, .50, 0),
    ('ALI-003', 'Cacao premium 250 g',     'Alimentos',         29500, .48, .05),
    ('SAL-001', 'Kit de cuidado facial',   'Salud y belleza',  149000, .40, .19),
    ('SAL-002', 'Protector solar FPS 50',  'Salud y belleza',   68000, .42, .19),
    ('MOD-001', 'Tenis running',           'Moda',             389000, .52, .19),
    ('MOD-002', 'Chaqueta impermeable',    'Moda',             259000, .50, .19)
) AS v (sku, nombre, cat, precio, k, iva)
JOIN ventas.categoria c ON c.nombre = v.cat;

/* 900 clientes, repartidos por ciudad con un peso aproximado a su tamaño de mercado */
INSERT INTO ventas.cliente (segmento_id, ciudad_id, fecha_alta_utc)
SELECT CASE WHEN x.r < .55 THEN 1 WHEN x.r < .85 THEN 2 WHEN x.r < .95 THEN 3 ELSE 4 END,
       (SELECT w.ciudad_id FROM (
            SELECT c.ciudad_id,
                   sum(v.peso) OVER (ORDER BY c.ciudad_id) AS acum,
                   sum(v.peso) OVER ()                     AS total
            FROM ventas.ciudad c
            JOIN (VALUES ('11001', 30), ('05001', 12), ('05266', 3), ('05615', 3), ('76001', 10), ('76520', 2),
                         ('76109', 1), ('08001', 7), ('08758', 2), ('68001', 5), ('68276', 2), ('13001', 6),
                         ('25754', 2), ('25175', 2), ('25899', 1), ('54001', 4), ('66001', 2), ('66170', 1),
                         ('17001', 2), ('73001', 2)) AS v (codigo, peso) ON v.codigo = c.codigo_dane
        ) w
        WHERE w.acum >= x.r2 * w.total
        ORDER BY w.acum LIMIT 1),
       (now() AT TIME ZONE 'utc') - floor(random() * 1100) * interval '1 day'
FROM (SELECT random() AS r, random() AS r2 FROM generate_series(1, 900)) x;

/* ~8.000 pedidos en los últimos 1.100 días (07:00–21:00 hora Colombia), diciembre pesa más */
INSERT INTO ventas.pedido (cliente_id, ciudad_id, metodo_pago_id, estado, fecha_utc)
SELECT c.cliente_id, c.ciudad_id,
       CASE WHEN x.m < .34 THEN 2 WHEN x.m < .64 THEN 3 WHEN x.m < .82 THEN 1 ELSE 4 END,
       CASE WHEN random() < .03 THEN 'ANULADO' ELSE 'PAGADO' END,
       x.fecha
FROM (
    SELECT (SELECT min(cliente_id) FROM ventas.cliente) + floor(random() * 900)::int AS cid,
           random() AS m,
           date_trunc('day', (now() AT TIME ZONE 'utc') - floor(random() * 1100) * interval '1 day')
             + interval '12 hours' + floor(random() * 840) * interval '1 minute' AS fecha
    FROM generate_series(1, 9000)
) x
JOIN ventas.cliente c ON c.cliente_id = x.cid
WHERE x.fecha <= (now() AT TIME ZONE 'utc')
  AND (extract(month FROM x.fecha) = 12 OR random() < .8)
ORDER BY x.fecha;

/* 1 a 3 líneas por pedido */
INSERT INTO ventas.pedido_detalle (pedido_id, linea, producto_id, cantidad, precio_unitario, costo_unitario, tasa_iva)
SELECT l.pedido_id, l.linea, pr.producto_id,
       CASE WHEN pr.precio_lista > 1000000 THEN 1 ELSE 1 + floor(random() * 6)::int END,
       pr.precio_lista, pr.costo_unitario, pr.tasa_iva
FROM (
    SELECT p.pedido_id, g.linea,
           (SELECT min(producto_id) FROM ventas.producto) + floor(random() * 14)::int AS prod
    FROM ventas.pedido p
    -- "+ 0 * p.pedido_id" obliga a recalcular el número aleatorio de líneas por cada pedido
    CROSS JOIN LATERAL generate_series(1, 1 + floor(random() * 3)::int + 0 * p.pedido_id::int) AS g (linea)
) l
JOIN ventas.producto pr ON pr.producto_id = l.prod;

ANALYZE ventas.pedido;
ANALYZE ventas.pedido_detalle;
