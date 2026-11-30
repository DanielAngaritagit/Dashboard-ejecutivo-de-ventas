# syntax=docker/dockerfile:1

# ---- Etapa de build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Primero sólo el .csproj: mientras no cambien las dependencias, "dotnet restore" queda en caché.
COPY backend/DashboardVentas.Api/DashboardVentas.Api.csproj backend/DashboardVentas.Api/
RUN dotnet restore backend/DashboardVentas.Api/DashboardVentas.Api.csproj

# Los scripts SQL se embeben en el ensamblado (la API crea el esquema en una base vacía).
COPY database/ database/
COPY backend/ backend/
RUN dotnet publish backend/DashboardVentas.Api/DashboardVentas.Api.csproj -c Release -o /app --no-restore

# ---- Etapa final (runtime) ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# GC "Workstation": el modo Server reserva memoria por núcleo y puede abortar el proceso
# en los 512 MB del plan gratis de Render.
ENV DOTNET_gcServer=0 \
    ASPNETCORE_ENVIRONMENT=Production

COPY --from=build /app .
# El frontend (HTML/CSS/JS) lo sirve la misma API: una sola URL, sin CORS.
COPY frontend/ wwwroot/

# Usuario sin privilegios (la imagen base ya trae "app").
USER app

EXPOSE 8080
# Render inyecta PORT en tiempo de ejecución; en local cae al 8080.
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-8080} dotnet DashboardVentas.Api.dll"]
