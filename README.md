# Dashboard Analítico Ejecutivo de Ventas y Clientes (Colombia)

Tablero web responsive (Bootstrap 5 + Chart.js + DataTables) con API .NET 10 sobre SQL Server.
Moneda COP, hora de Colombia (UTC-5) y clientes seudonimizados (Ley 1581 de 2012).

```
dashboard-ventas-co/
├── frontend/                 ← se sirve con Apache: http://localhost/dashboard-ventas-co/frontend/
│   ├── index.html            maquetado (KPIs, filtros, gráficas, tabla, exportación)
│   ├── css/dashboard.css     tema claro/oscuro (variables CSS, paleta apta para daltonismo)
│   └── js/
│       ├── formato-co.js     COP ($ 1.234.567), fechas America/Bogota
│       ├── charts.js         configuración Chart.js (líneas, barras, dona) + cambio de tema
│       ├── dashboard.js      filtros → AJAX (fetch) → KPIs/gráficas/tabla, auto-actualización
│       ├── exportacion.js    Excel (SheetJS) y PDF (jsPDF + AutoTable) con lista blanca de columnas
│       └── mock-api.js       API simulada con el MISMO contrato JSON (modo demostración)
├── backend/DashboardVentas.Api/   .NET 10, Dapper, Microsoft.Data.SqlClient
│   ├── Controllers/DashboardController.cs   GET /api/dashboard/{catalogos|resumen|detalle}
│   ├── Data/DashboardRepository.cs          consultas agregadas parametrizadas
│   ├── Services/Seudonimizador.cs           HMAC-SHA256 → CLI-XXXXXXXXXXXX
│   └── Services/ZonaHorariaColombia.cs
└── database/
    ├── 01_esquema.sql        tablas, vista vw_LineaVenta, índices, rol de mínimo privilegio
    └── 02_datos_demo.sql     ~3 años de pedidos sintéticos
```

## Puesta en marcha

1. **Base de datos** (SQL Server 2019+ / Azure SQL): ejecutar `database/01_esquema.sql` y luego `02_datos_demo.sql`.
2. **API**
   ```bash
   cd backend/DashboardVentas.Api
   dotnet user-secrets set "Seudonimizacion:ClaveHmac" "<mínimo 32 caracteres aleatorios>"
   # ajustar ConnectionStrings:DashboardVentas en appsettings.json si no es localhost con Windows Auth
   dotnet run            # http://localhost:5080  ·  prueba: GET /salud
   ```
3. **Frontend**: abrir `http://localhost/dashboard-ventas-co/frontend/`. La URL de la API se configura en
   `window.DASHBOARD_CONFIG` al final de `index.html`.

Sin la API encendida el tablero funciona en **modo demostración** (insignia amarilla "Datos de demostración").
Ese modo sólo se activa si la API es *inalcanzable* y `permitirDemo: true`; un error HTTP (p. ej. SQL caído)
se muestra como error y **nunca** se reemplaza por datos falsos. En producción: `permitirDemo: false`.

## Contrato de la API

| Endpoint | Parámetros | Respuesta |
|---|---|---|
| `GET /api/dashboard/catalogos` | — | `categorias[]`, `departamentos[{nombre, ciudades[]}]`, `segmentos[]`, `metodosPago[]` |
| `GET /api/dashboard/resumen` | `desde`, `hasta` (AAAA-MM-DD, calendario Colombia), `categoria`, `departamento`, `ciudad`, `segmento`, `granularidad=mes\|trimestre`, `topMetrica=venta\|unidades` | `kpis`, `kpisAnterior`, `tendencia[]`, `topProductos[]`, `departamentos[]`, `metodosPago[]`, `generadoEn` (-05:00) |
| `GET /api/dashboard/detalle` | mismos filtros + `max` (1–50.000) | `total`, `truncado`, `filas[]` (cliente seudonimizado) |

Errores de validación → `400` en formato ProblemDetails. Caché de salida 60 s por combinación de filtros; límite de 120 peticiones/min por IP.

## Definición de los KPIs

| KPI | Fórmula |
|---|---|
| Venta total | Σ cantidad × precio unitario (sin IVA), pedidos `PAGADO` |
| Ventas con IVA | Venta total + Σ base × tasa IVA del producto (19 %, 5 % o 0 %) |
| Margen de ganancia | (Venta neta − costo) / venta neta. La variación se muestra en puntos porcentuales (pp) |
| Churn rate | Clientes que compraron en la ventana anterior de igual duración y **no** en la actual ÷ clientes de esa ventana anterior. Respeta los filtros |
| Ticket promedio | Ventas con IVA ÷ pedidos |
| Cantidad de pedidos | Pedidos distintos con al menos una línea que cumple los filtros |

Cada KPI se compara con el periodo inmediatamente anterior de igual duración (flecha + texto + color, nunca sólo color).
Con filtro de categoría, las cifras corresponden únicamente a las líneas de esa categoría.

## Colombia: moneda, hora y datos personales

- **COP**: `Intl.NumberFormat('es-CO')` → `$ 1.234.567` (punto de miles, coma decimal). Abreviado: `$ 7.112,3 M`.
  En Excel los montos se guardan como **números** con formato `"$" #,##0` (se pueden sumar y filtrar).
- **Hora**: SQL guarda `FechaUtc`; la columna calculada `FechaCo = DATEADD(HOUR,-5,FechaUtc)` es persistida e indexable
  (Colombia no tiene horario de verano). Los filtros son días calendario de Colombia y la API responde con offset `-05:00`.
- **Ley 1581 de 2012 (Habeas Data)**:
  - Los datos personales viven en el esquema `pii`; el rol de la API tiene `DENY` sobre ese esquema y sólo lee `vw_LineaVenta`.
  - El id interno del cliente se convierte en seudónimo con HMAC-SHA256 en la API (la clave nunca llega al navegador).
  - Los archivos exportados usan una lista blanca de columnas, re-seudonimizan cualquier identificador que no lo esté
    e incluyen el aviso legal (hoja *Metadatos* del Excel y pie de página del PDF).
  - La seudonimización **no** es anonimización: con la clave y la base es posible re-identificar. Trate los reportes como
    información interna y proteja la clave como un secreto.

## Antes de producción

- Autenticación (JWT / Entra ID) y `[Authorize]` en el controlador: hoy la API no exige login.
- HTTPS en Apache y en la API; `Cors:OrigenesPermitidos` con el dominio real.
- `permitirDemo: false` en `index.html`.
- Con más de ~10 M de líneas, considerar el índice columnstore comentado en `01_esquema.sql`.

## Verificado

- `dotnet build` sin errores ni advertencias. La API arranca, `/salud` responde y la validación de fechas devuelve 400.
- Frontend revisado en Chrome a 1440 px y 375 px (sin desbordamiento horizontal), en modo demostración.
- **No probado**: las consultas contra un SQL Server real (no hay uno instalado en este equipo).
