# Dashboard Analítico Ejecutivo de Ventas y Clientes (Colombia)

Tablero web responsive (Bootstrap 5 + Chart.js + DataTables) servido por una API .NET 10 sobre PostgreSQL (Neon).
Moneda COP, hora de Colombia (UTC-5) y clientes seudonimizados (Ley 1581 de 2012).

> **Motor de base de datos:** el proyecto usa **PostgreSQL** en lugar de SQL Server para poder desplegarlo gratis
> en Neon. La arquitectura es la misma: API .NET con endpoints JSON que agregan los datos en la base.

```
├── Dockerfile · render.yaml     despliegue en Render (una sola URL: la API sirve también el frontend)
├── frontend/                    HTML, CSS (tema claro/oscuro) y JS
│   └── js/
│       ├── formato-co.js        COP ($ 1.234.567) y fechas America/Bogota
│       ├── charts.js            Chart.js: líneas, barras, dona; cambio de tema
│       ├── dashboard.js         filtros → AJAX (fetch) → KPIs, gráficas y tabla
│       ├── exportacion.js       Excel (SheetJS) y PDF (jsPDF + AutoTable), lista blanca de columnas
│       └── mock-api.js          datos de demostración (sólo al abrirlo desde Apache local sin API)
├── backend/DashboardVentas.Api/ .NET 10 + Dapper + Npgsql
│   ├── Controllers/DashboardController.cs   GET /api/dashboard/{catalogos|resumen|detalle}
│   ├── Data/DashboardRepository.cs          consultas agregadas parametrizadas (PostgreSQL)
│   ├── Data/InicializadorBaseDatos.cs       crea tablas y datos demo si la base está vacía
│   └── Services/                            seudonimización HMAC y hora de Colombia
└── database/
    ├── 01_esquema.sql           tablas, vista vw_linea_venta, índices
    ├── 02_datos_demo.sql        ~3 años de pedidos sintéticos
    └── 03_rol_lectura.sql       (opcional) usuario de sólo lectura para la API
```

## Desplegar gratis en Neon + Render

### 1. Neon (base de datos)

1. https://neon.tech → **Create project** → nombre `dashboard-ventas`.
   **Region: AWS US East 1 (N. Virginia)**, la misma zona que el servicio de Render (paso 2), para que cada consulta no cruce el continente.
2. Copiar la **Connection string** tal cual (`postgresql://neondb_owner:…@ep-….neon.tech/neondb?sslmode=require…`).
   **No hay que reescribirla** al formato `Host=…;Port=…`: la API acepta las dos formas.
3. No hay que crear tablas ni instalar `psql`: la API las crea y carga los datos demo en su primer arranque.

### 2. Render (aplicación)

1. https://render.com → **New → Web Service** → repositorio `DanielAngaritagit/Dashboard-ejecutivo-de-ventas`.
   (Alternativa: **New → Blueprint** con el mismo repo; lee `render.yaml` y sólo pide la cadena de conexión).
2. **Runtime: Docker** (lo detecta solo) · **Region: Virginia** · **Instance Type: Free** · **Health Check Path: `/salud`**.
3. **Environment Variables**:

   | Variable | Valor |
   |---|---|
   | `ConnectionStrings__DashboardVentas` | la cadena de Neon del paso 1 |
   | `Seudonimizacion__ClaveHmac` | texto aleatorio de 32+ caracteres (botón **Generate** de Render) |
   | `BaseDatos__InicializarSiVacia` | `true` |
   | `BaseDatos__CargarDatosDemo` | `true` |

4. **Create Web Service**. Cuando quede **Live**, abrir `https://<nombre>.onrender.com`: la insignia superior
   debe decir **"API en vivo"** (verde). El primer arranque tarda un poco más porque crea las tablas.
5. Después del primer arranque exitoso, cambiar `BaseDatos__CargarDatosDemo` a `false` (no es obligatorio: los scripts
   sólo corren si la base está vacía, pero así queda explícito).

> **La clave HMAC no se debe cambiar después**: cambia todos los seudónimos de clientes (los Excel ya exportados
> dejarían de coincidir con los nuevos). Guárdela también fuera de Render.

### Problemas comunes

- **Insignia roja / toast "La API respondió con error (HTTP 500)"**: revisar **Logs** en Render; casi siempre es la cadena de
  conexión (espacios al pegar) o falta `Seudonimizacion__ClaveHmac` (en producción la API se niega a arrancar sin ella).
- **Tarda 30–60 s en abrir**: el plan gratis duerme el servicio tras 15 min sin visitas. Es normal.
- **Datos públicos**: la API no tiene login. Con datos demo está bien para portafolio; **antes de cargar ventas reales**
  agregue autenticación (JWT / Entra ID) y use el usuario de sólo lectura de `database/03_rol_lectura.sql`.

## Desarrollo local

```bash
cd backend/DashboardVentas.Api
dotnet user-secrets set "ConnectionStrings:DashboardVentas" "Host=localhost;Port=5432;Database=dashboard;Username=postgres;Password=..."
dotnet user-secrets set "Seudonimizacion:ClaveHmac" "<32+ caracteres aleatorios>"
dotnet run            # http://localhost:5080 (tablero + API). En Development crea tablas y datos demo solo.
```

Abrir `http://localhost/dashboard-ventas-co/frontend/` (Apache) también funciona: usa la API en `localhost:5080` y, si no
está encendida, muestra datos de demostración con una insignia amarilla. Servido por la API (Render) **nunca** usa datos demo.

## Contrato de la API

| Endpoint | Parámetros | Respuesta |
|---|---|---|
| `GET /api/dashboard/catalogos` | — | `categorias[]`, `departamentos[{nombre, ciudades[]}]`, `segmentos[]`, `metodosPago[]` |
| `GET /api/dashboard/resumen` | `desde`, `hasta` (AAAA-MM-DD, calendario Colombia), `categoria`, `departamento`, `ciudad`, `segmento`, `granularidad=mes\|trimestre`, `topMetrica=venta\|unidades` | `kpis`, `kpisAnterior`, `tendencia[]`, `topProductos[]`, `departamentos[]`, `metodosPago[]`, `generadoEn` (-05:00) |
| `GET /api/dashboard/detalle` | mismos filtros + `max` (1–50.000) | `total`, `truncado`, `filas[]` (cliente seudonimizado) |
| `GET /salud` | — | estado y hora de Colombia (health check de Render) |

Errores de validación → `400` (ProblemDetails). Caché de salida 60 s por combinación de filtros; 120 peticiones/min por IP.

## Definición de los KPIs

| KPI | Fórmula |
|---|---|
| Venta total | Σ cantidad × precio unitario (sin IVA), pedidos `PAGADO` |
| Ventas con IVA | Venta total + Σ base × tasa IVA del producto (19 %, 5 % o 0 %) |
| Margen de ganancia | (venta neta − costo) / venta neta; variación en puntos porcentuales (pp) |
| Churn rate | Clientes que compraron en la ventana anterior de igual duración y **no** en la actual ÷ clientes de esa ventana anterior |
| Ticket promedio | Ventas con IVA ÷ pedidos |
| Cantidad de pedidos | Pedidos distintos con al menos una línea que cumple los filtros |

Cada KPI se compara con el periodo anterior de igual duración (flecha + texto + color, nunca sólo color).

## Colombia: moneda, hora y datos personales

- **COP**: `Intl.NumberFormat('es-CO')` → `$ 1.234.567`; abreviado `$ 7.112,3 M`. En Excel los montos son números con formato `"$" #,##0`.
- **Hora**: se guarda `fecha_utc`; `fecha_co` es una columna generada (`fecha_utc - 5 h`, Colombia no tiene horario de verano)
  e indexada. La API responde con offset `-05:00`.
- **Ley 1581 de 2012**: los datos personales viven en el esquema `pii`, que la API no consulta; el id del cliente sale como
  seudónimo HMAC-SHA256 (`CLI-XXXXXXXXXXXX`); los exportables usan lista blanca de columnas e incluyen el aviso legal.
  Seudonimizar no es anonimizar: con la clave y la base se puede re-identificar, así que la clave es un secreto.

## Verificado

- `dotnet build` sin errores ni advertencias.
- Contra un PostgreSQL 18 local, en una base vacía: la API creó el esquema y los datos demo al arrancar, respondió los
  3 endpoints con filtros combinados, aceptó la cadena en formato `postgresql://` y sirvió el tablero ("API en vivo").
- **No probado**: la imagen Docker (no hay Docker en este equipo) ni el despliegue real en Render/Neon.
