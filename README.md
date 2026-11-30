# Dashboard Analítico Ejecutivo de Ventas y Clientes (Colombia)

> **Datos de demostración:** los datos incluidos son representativos y se usan para la muestra de funcionalidad;
> no corresponden a ninguna empresa real. El tablero lo indica en la pantalla de inicio de sesión, en el propio
> tablero y en los reportes exportados (se desactiva en *Administración → Ajustes*).

Tablero web responsive (Bootstrap 5 + Chart.js + DataTables) servido por una API .NET 10 sobre PostgreSQL (Neon),
con inicio de sesión. Moneda COP, hora de Colombia (UTC-5) y clientes seudonimizados (Ley 1581 de 2012).

> **Motor de base de datos:** el proyecto usa **PostgreSQL** en lugar de SQL Server para poder desplegarlo gratis
> en Neon. La arquitectura es la misma: API .NET con endpoints JSON que agregan los datos en la base.

```
├── Dockerfile · render.yaml     despliegue en Render (una sola URL: la API sirve también el frontend)
├── frontend/
│   ├── publico/                 inicio de sesión y configuración inicial (lo único accesible sin sesión)
│   ├── index.html · admin.html  tablero y página de Administración (usuarios y ajustes)
│   ├── css/                     tema claro/oscuro
│   └── js/
│       ├── formato-co.js        COP ($ 1.234.567) y fechas America/Bogota
│       ├── charts.js            Chart.js: líneas, barras, dona; cambio de tema
│       ├── cuenta.js            sesión, menú de usuario y cambio de contraseña
│       ├── admin.js             gestión de cuentas y ajustes
│       ├── dashboard.js         filtros → AJAX (fetch) → KPIs, gráficas y tabla
│       ├── exportacion.js       Excel (SheetJS) y PDF (jsPDF + AutoTable), lista blanca de columnas
│       └── mock-api.js          datos generados en el navegador (sólo vista previa desde Apache local)
├── backend/DashboardVentas.Api/ .NET 10 + Dapper + Npgsql
│   ├── Controllers/             DashboardController (datos) · AuthController (sesión) · AdminController (cuentas)
│   ├── Data/                    consultas agregadas e inicializador de la base
│   ├── Seguridad/               usuarios y llaves de sesión en PostgreSQL
│   └── Services/                seudonimización HMAC y hora de Colombia
└── database/
    ├── 01_esquema.sql           tablas, vista vw_linea_venta, índices
    ├── 02_datos_demo.sql        ~3 años de pedidos representativos
    ├── 03_rol_lectura.sql       (opcional) usuario de mínimo privilegio para la API
    └── 04_seguridad.sql         usuarios, ajustes y llaves de sesión
```

## Cuentas e inicio de sesión

**Primer uso.** Cuando todavía no existe ningún usuario, la pantalla de login se convierte en **"Crear cuenta de
administrador"**. Pide un **código de configuración de un solo uso** que sólo aparece en los registros del servidor
(en Render: el servicio → **Logs**, busque `CONFIGURACIÓN INICIAL`). Así nadie ajeno puede tomar el control de un
despliegue recién publicado. El código cambia cada vez que el servicio se reinicia.

**Administración** (menú de usuario → *Administración*, sólo para administradores):

- Crear cuentas con nombre, correo, rol y contraseña inicial (con botón para generar una contraseña segura).
- Editar nombre y rol, activar o desactivar cuentas y restablecer contraseñas.
- Elegir una cuenta **Demo** para mostrar su correo y contraseña en la pantalla de login, para que posibles
  compradores prueben el producto sin pedir acceso.
- Activar o desactivar el aviso de datos representativos.

| Rol | Puede |
|---|---|
| Administrador | Ver el tablero, exportar y gestionar cuentas y ajustes |
| Gerente | Ver el tablero y exportar reportes |
| Demo | Lo mismo que Gerente, pero no puede cambiar su contraseña (cuenta compartida) |

Cada usuario puede **cambiar su propia contraseña** desde el menú. No hay registro público: las cuentas las crea un
administrador, porque el tablero muestra información de ventas de la empresa.

**Seguridad:**

- Todo el tablero y la API exigen sesión; sin ella, las páginas redirigen a `/login.html` y la API responde `401`.
- Contraseñas guardadas sólo como hash **PBKDF2**: mínimo 10 caracteres, con letras y números.
- Sesión en cookie `HttpOnly`, `Secure` y `SameSite=Strict`: 8 horas con renovación por actividad, o 7 días con
  "Mantener la sesión iniciada". Sobrevive a los reinicios de Render (las llaves se guardan en PostgreSQL).
- Desactivar una cuenta, cambiar su rol o su contraseña cierra sus sesiones abiertas en menos de un minuto.
- Siempre debe quedar al menos un administrador activo, y nadie puede quitarse a sí mismo el rol ni desactivarse.
- Fuerza bruta: bloqueo de 15 minutos tras 5 intentos fallidos y máximo 10 intentos por minuto por IP. El mensaje de
  error no revela qué correos están registrados.
- La contraseña de la cuenta demo marcada para mostrarse en el login se guarda legible a propósito, porque es pública.
  Sólo se permite para cuentas con rol Demo.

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

4. **Create Web Service**. Al quedar **Live**, abrir **Logs**, copiar el código de `CONFIGURACIÓN INICIAL` y abrir
   `https://<nombre>.onrender.com`: crear la cuenta de administrador. Desde ahí se crean las demás en *Administración*.

> **La clave HMAC no se debe cambiar después**: cambia todos los seudónimos de clientes. Guárdela también fuera de Render.

### Problemas comunes

- **"El código de configuración no es válido"**: el servicio se reinició (el plan gratis lo duerme) y el código cambió.
  Copie el más reciente de **Logs**.
- **Se olvidó la contraseña del único administrador**: en el SQL Editor de Neon ejecute
  `DELETE FROM seguridad.usuario;` y la pantalla volverá a pedir la configuración inicial (los datos de ventas no se tocan).
- **Toast "La API respondió con error (HTTP 500)"**: revisar **Logs**; casi siempre es la cadena de conexión o falta
  `Seudonimizacion__ClaveHmac` (en producción la API no arranca sin ella).
- **Tarda 30–60 s en abrir**: el plan gratis duerme el servicio tras 15 min sin visitas. Es normal.

## Desarrollo local

```bash
cd backend/DashboardVentas.Api
dotnet user-secrets set "ConnectionStrings:DashboardVentas" "Host=localhost;Port=5432;Database=dashboard;Username=postgres;Password=..."
dotnet user-secrets set "Seudonimizacion:ClaveHmac" "<32+ caracteres aleatorios>"
dotnet run            # http://localhost:5080 (crea tablas y datos demo; el código de configuración sale en la consola)
```

Abrir `http://localhost/dashboard-ventas-co/frontend/` desde Apache sirve como **vista previa del diseño** sin API ni
login, con datos generados en el navegador. Servido por la API (Render) siempre exige sesión y lee de la base.

## Contrato de la API

| Endpoint | Sesión | Descripción |
|---|---|---|
| `GET /api/auth/config` | No | `{ requiereConfiguracion, modoDemostracion, demo }` para la pantalla de login |
| `POST /api/auth/configuracion-inicial` | No | `{ codigo, nombre, email, password }` → primer administrador (sólo si no hay usuarios) |
| `POST /api/auth/login` | No | `{ email, password, recordar }` → cookie de sesión · `401` credenciales · `429` bloqueo |
| `POST /api/auth/logout` | Sí | Cierra la sesión |
| `GET /api/auth/yo` | Sí | `{ nombre, email, rol }` |
| `POST /api/auth/cambiar-clave` | Sí | `{ actual, nueva }` (no disponible para Demo) |
| `GET/POST /api/admin/usuarios` · `PUT /api/admin/usuarios/{id}` · `POST /api/admin/usuarios/{id}/clave` | Administrador | Listar, crear, editar y restablecer contraseña |
| `GET/PUT /api/admin/ajustes` | Administrador | Aviso de datos representativos y acceso demo del login |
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
- Contra PostgreSQL 18 local, en una base vacía: creación automática de tablas y datos demo; configuración inicial
  con código; creación de cuentas (incluidos nombres con tildes); permisos por rol; acceso demo en el login;
  cambio y restablecimiento de contraseña; cierre de sesiones al desactivar o restablecer; protección del último
  administrador; bloqueo tras 5 fallos; límite por IP; la sesión sigue válida tras reiniciar la API; login,
  configuración inicial, tablero y Administración en escritorio y móvil (375 px).
- **No probado**: la imagen Docker (no hay Docker en este equipo) ni el despliegue en Render.
- Las llaves de sesión se guardan sin cifrar en la tabla `seguridad.llave_proteccion` (ASP.NET lo advierte en el log).
  Quien pueda leer la base podría falsificar sesiones; proteja el acceso a Neon.
