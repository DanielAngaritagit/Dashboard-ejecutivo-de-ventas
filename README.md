# Dashboard Analítico Ejecutivo de Ventas y Clientes (Colombia)

> **Datos de demostración:** los datos incluidos son representativos y se usan para la muestra de funcionalidad;
> no corresponden a ninguna empresa real. El tablero lo indica en la pantalla de inicio de sesión, en el propio
> tablero y en los reportes exportados (se desactiva con `Aplicacion__ModoDemostracion=false`).

Tablero web responsive (Bootstrap 5 + Chart.js + DataTables) servido por una API .NET 10 sobre PostgreSQL (Neon),
con inicio de sesión. Moneda COP, hora de Colombia (UTC-5) y clientes seudonimizados (Ley 1581 de 2012).

> **Motor de base de datos:** el proyecto usa **PostgreSQL** en lugar de SQL Server para poder desplegarlo gratis
> en Neon. La arquitectura es la misma: API .NET con endpoints JSON que agregan los datos en la base.

```
├── Dockerfile · render.yaml     despliegue en Render (una sola URL: la API sirve también el frontend)
├── frontend/
│   ├── publico/                 pantalla de inicio de sesión (lo único accesible sin sesión)
│   ├── index.html · css/        tablero, tema claro/oscuro
│   └── js/
│       ├── formato-co.js        COP ($ 1.234.567) y fechas America/Bogota
│       ├── charts.js            Chart.js: líneas, barras, dona; cambio de tema
│       ├── dashboard.js         sesión, filtros → AJAX (fetch) → KPIs, gráficas y tabla
│       ├── exportacion.js       Excel (SheetJS) y PDF (jsPDF + AutoTable), lista blanca de columnas
│       └── mock-api.js          datos generados en el navegador (sólo vista previa desde Apache local)
├── backend/DashboardVentas.Api/ .NET 10 + Dapper + Npgsql
│   ├── Controllers/             DashboardController (datos) · AuthController (login/logout)
│   ├── Data/                    consultas agregadas e inicializador de la base
│   ├── Seguridad/               usuarios y llaves de sesión en PostgreSQL
│   └── Services/                seudonimización HMAC y hora de Colombia
└── database/
    ├── 01_esquema.sql           tablas, vista vw_linea_venta, índices
    ├── 02_datos_demo.sql        ~3 años de pedidos representativos
    ├── 03_rol_lectura.sql       (opcional) usuario de mínimo privilegio para la API
    └── 04_seguridad.sql         usuarios del tablero y llaves de sesión
```

## Inicio de sesión

- Todo el tablero y la API exigen sesión; sin ella, las páginas redirigen a `/login.html` y la API responde `401`.
- Contraseñas guardadas sólo como hash **PBKDF2** (ASP.NET Core Identity), nunca en texto plano.
- Sesión en cookie `HttpOnly`, `Secure` y `SameSite=Strict`: 8 horas con renovación por actividad, o 7 días con
  "Mantener la sesión iniciada". Las llaves que la cifran se guardan en PostgreSQL, así la sesión sobrevive
  cuando Render reinicia o "despierta" el servicio.
- Protección contra fuerza bruta: la cuenta se bloquea 15 minutos tras 5 intentos fallidos, y cada IP tiene un
  máximo de 10 intentos por minuto. Los mensajes de error no revelan qué correos están registrados.
- Si un usuario se desactiva en la base, su sesión se cierra en máximo 5 minutos.

**Cuentas.** Se crean al arrancar a partir de variables de entorno (no hay credenciales en el repositorio):

| Cuenta | Variables | Notas |
|---|---|---|
| Administrador | `Auth__AdminEmail`, `Auth__AdminPassword` (mín. 12 caracteres), `Auth__AdminNombre` | Se crea una sola vez; cambiar la variable después **no** cambia la contraseña |
| Demo (opcional) | `Auth__DemoEmail`, `Auth__DemoPassword` | Para que posibles compradores prueben el producto. Su contraseña sigue a la variable |
| — | `Auth__MostrarCredencialesDemo=true` | Muestra el acceso demo en la pantalla de login con un botón "Usar" |

## Desplegar gratis en Neon + Render

### 1. Neon (base de datos)

1. https://neon.tech → **Create project** → nombre `dashboard-ventas` → **Region: AWS US East 1 (N. Virginia)**,
   la misma zona que el servicio de Render, para que cada consulta no cruce el continente.
2. Copiar la **Connection string** tal cual (`postgresql://neondb_owner:…`). La API acepta ese formato directamente.
3. No hay que crear tablas ni instalar `psql`: la API las crea en su primer arranque.

### 2. Render (aplicación)

1. https://render.com → **New → Web Service** → este repositorio (o **New → Blueprint**, que lee `render.yaml`).
2. **Runtime: Docker** · **Region: Virginia** · **Instance Type: Free** · **Health Check Path: `/salud`**.
3. **Environment Variables**:

   | Variable | Valor |
   |---|---|
   | `ConnectionStrings__DashboardVentas` | la cadena de Neon |
   | `Seudonimizacion__ClaveHmac` | botón **Generate** de Render (32+ caracteres) |
   | `BaseDatos__InicializarSiVacia` | `true` |
   | `BaseDatos__CargarDatosDemo` | `true` |
   | `Auth__AdminEmail` · `Auth__AdminPassword` · `Auth__AdminNombre` | su cuenta de administrador |
   | `Auth__DemoEmail` · `Auth__DemoPassword` | (opcional) cuenta demo para clientes |
   | `Auth__MostrarCredencialesDemo` | `true` si quiere mostrar el acceso demo en el login |
   | `Aplicacion__ModoDemostracion` | `true` (aviso de datos representativos) |

4. **Create Web Service**. Al quedar **Live**, abrir `https://<nombre>.onrender.com` → pantalla de login.

> **La clave HMAC no se debe cambiar después**: cambia todos los seudónimos de clientes. Guárdela también fuera de Render.

### Problemas comunes

- **"No hay usuarios activos" en los Logs**: faltan `Auth__AdminEmail`/`Auth__AdminPassword`, o la contraseña tiene
  menos de 12 caracteres (el log lo indica).
- **Toast "La API respondió con error (HTTP 500)"**: revisar **Logs**; casi siempre es la cadena de conexión o falta
  `Seudonimizacion__ClaveHmac` (en producción la API no arranca sin ella).
- **Tarda 30–60 s en abrir**: el plan gratis duerme el servicio tras 15 min sin visitas. Es normal.

## Desarrollo local

```bash
cd backend/DashboardVentas.Api
dotnet user-secrets set "ConnectionStrings:DashboardVentas" "Host=localhost;Port=5432;Database=dashboard;Username=postgres;Password=..."
dotnet user-secrets set "Seudonimizacion:ClaveHmac" "<32+ caracteres aleatorios>"
dotnet user-secrets set "Auth:AdminEmail" "admin@ejemplo.co"
dotnet user-secrets set "Auth:AdminPassword" "<12+ caracteres>"
dotnet run            # http://localhost:5080 (login + tablero + API). En Development crea tablas y datos demo solo.
```

Abrir `http://localhost/dashboard-ventas-co/frontend/` desde Apache sirve como **vista previa del diseño** sin API ni
login, con datos generados en el navegador. Servido por la API (Render) siempre exige sesión y lee de la base.

## Contrato de la API

| Endpoint | Sesión | Descripción |
|---|---|---|
| `POST /api/auth/login` | No | `{ email, password, recordar }` → cookie de sesión · `401` credenciales · `429` bloqueo |
| `POST /api/auth/logout` | Sí | Cierra la sesión |
| `GET /api/auth/yo` | Sí | `{ nombre, email, rol }` |
| `GET /api/auth/config` | No | `{ modoDemostracion, demo }` para la pantalla de login |
| `GET /api/dashboard/catalogos` | Sí | categorías, departamentos→ciudades, segmentos, métodos de pago |
| `GET /api/dashboard/resumen` | Sí | `desde`, `hasta` (AAAA-MM-DD), `categoria`, `departamento`, `ciudad`, `segmento`, `granularidad=mes\|trimestre`, `topMetrica=venta\|unidades` → KPIs, KPIs del periodo anterior, tendencia, top 5, departamentos, métodos de pago |
| `GET /api/dashboard/detalle` | Sí | mismos filtros + `max` (1–50.000) → filas con el cliente seudonimizado |
| `GET /salud` | No | estado (health check de Render) |

## Definición de los KPIs

| KPI | Fórmula |
|---|---|
| Venta total | Σ cantidad × precio unitario (sin IVA), pedidos `PAGADO` |
| Ventas con IVA | Venta total + Σ base × tasa IVA del producto (19 %, 5 % o 0 %) |
| Margen de ganancia | (venta neta − costo) / venta neta; variación en puntos porcentuales (pp) |
| Churn rate | Clientes que compraron en la ventana anterior de igual duración y **no** en la actual ÷ clientes de esa ventana anterior |
| Ticket promedio | Ventas con IVA ÷ pedidos |
| Cantidad de pedidos | Pedidos distintos con al menos una línea que cumple los filtros |

## Colombia: moneda, hora y datos personales

- **COP**: `$ 1.234.567`; abreviado `$ 7.112,3 M`. En Excel los montos son números con formato `"$" #,##0`.
- **Hora**: se guarda `fecha_utc`; `fecha_co` es una columna generada (`fecha_utc - 5 h`) e indexada. La API responde con offset `-05:00`.
- **Ley 1581 de 2012**: los datos personales viven en el esquema `pii`, que la API no consulta; el cliente sale como
  seudónimo HMAC-SHA256 (`CLI-XXXXXXXXXXXX`); los exportables usan lista blanca de columnas e incluyen el aviso legal.

## Verificado

- `dotnet build` sin errores ni advertencias.
- Contra PostgreSQL 18 local, en una base vacía: creación automática de tablas, datos demo y cuentas; los endpoints con
  filtros; sin sesión → redirección al login y `401` en la API; login correcto, credenciales erróneas y correo
  inexistente (mismo mensaje); bloqueo tras 5 fallos; límite por IP; cierre de sesión; la sesión sigue válida tras
  reiniciar la API; tablero, menú de usuario y aviso de demostración en escritorio y móvil (375 px).
- **No probado**: la imagen Docker (no hay Docker en este equipo) ni el despliegue en Render.
- Las llaves de sesión se guardan sin cifrar en la tabla `seguridad.llave_proteccion` (ASP.NET lo advierte en el log).
  Quien pueda leer la base podría falsificar sesiones; proteja el acceso a Neon.
