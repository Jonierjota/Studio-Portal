# Studio Portal

Portal de acceso único del ecosistema Ophelia Studio: inicio de sesión (local, MFA y federado), organizaciones (tenants),
roles y permisos con alcance, catálogo de aplicaciones publicadas por los productos Studio, bandeja de tareas de Workflow y auditoría.
Es un producto independiente: usa SAC Web IA solo como referencia ([qué se reutilizó y qué no](docs/reutilizacion-sac.md)).

| | |
|---|---|
| Backend | .NET 10, API mínima, EF Core 10 + PostgreSQL, OpenIddict 7 (OIDC) |
| Cliente | Angular 22 (servido por la API en el mismo origen) |
| Seguridad | Sesión BFF en cookie HttpOnly, MFA TOTP, RBAC por tenant con alcance, política versionada, auditoría encadenada |
| Pruebas | 31 unitarias .NET, 22 de integración contra PostgreSQL real, 5 unitarias Angular, prueba de humo E2E en navegador |

## Requisitos

- .NET SDK 10.0.1xx (`global.json`), Node.js 22 y npm 10, PostgreSQL 16.
- Certificado de desarrollo HTTPS: `dotnet dev-certs https --trust`.

## Puesta en marcha local

```bash
# 1. Herramientas y cliente
dotnet tool restore
(cd src/Studio.Portal.Web && npm ci && npm run build)      # genera src/Studio.Portal.Api/wwwroot

# 2. Conexión a una base propia (no use la de SAC ni otra compartida)
export ConnectionStrings__Portal="Host=localhost;Database=studio_portal_dev;Username=postgres;Password=<su-clave-local>"
#   o bien: dotnet user-secrets --project src/Studio.Portal.Api set "ConnectionStrings:Portal" "<cadena>"

# 3. Migraciones y datos de referencia
dotnet run --project src/Studio.Portal.Api -- migrate

# 4. Primer administrador de plataforma: imprime un enlace de instalación de un solo uso (vence en 24 h)
dotnet run --project src/Studio.Portal.Api -- bootstrap

# 5. (Opcional, solo desarrollo) organizaciones ficticias demo-a y demo-b, invitaciones y clientes OIDC de referencia.
#    Imprime enlaces de invitación y secretos generados una sola vez.
dotnet run --project src/Studio.Portal.Api -- seed-demo --forms-origin https://localhost:7101 --bi-origin https://localhost:7102

# 6. Portal en https://localhost:5443
dotnet run --project src/Studio.Portal.Api --launch-profile https
```

En desarrollo los correos se guardan como archivos `.eml` en `.portal-data/mail` y las llaves de firma se generan en `.portal-data/keys`
(carpeta ignorada por git). Abra el enlace de instalación, cree el administrador y active el segundo factor.

### Aplicaciones de referencia (SSO entre dos productos)

```bash
Oidc__ClientSecret=<secreto de ref-forms impreso por seed-demo> dotnet run --project samples/Studio.Portal.SampleApp --launch-profile forms   # https://localhost:7101
Oidc__ClientSecret=<secreto de ref-bi impreso por seed-demo>    dotnet run --project samples/Studio.Portal.SampleApp --launch-profile bi      # https://localhost:7102
```

Con la misma sesión del portal, ambas aplicaciones entran sin volver a pedir credenciales y cada API solo acepta tokens de su audiencia.

### Datos ficticios de `seed-demo`

| Persona | Organización | Rol |
|---|---|---|
| admin-a@demo.local | Demo A | Administrador de tenant (MFA obligatorio) |
| ana@demo.local | Demo A / Demo B | Usuario de negocio (Forms + BI) / Lector de tableros (solo BI) |
| diego@demo.local | Demo A | Diseñador (sin permiso de publicar) |

## Pruebas

```bash
dotnet build Studio.Portal.slnx
dotnet test tests/Studio.Portal.UnitTests
# Integración: crea y elimina una base temporal por ejecución. Conexión sin base de datos:
PORTAL_TEST_CONNECTION="Host=localhost;Username=postgres;Password=<clave>" dotnet test tests/Studio.Portal.IntegrationTests
(cd src/Studio.Portal.Web && npx ng test --watch=false)
```

### Prueba de humo E2E

Requiere el portal en marcha sobre una base recién sembrada y Playwright disponible para Node:

```bash
dotnet run --project src/Studio.Portal.Api -- seed-demo > /tmp/seed.txt
SEED_FILE=/tmp/seed.txt SHOTS=/tmp node tests/e2e/smoke.cjs
```

## Configuración

Toda la configuración sensible llega por variables de entorno o almacén de secretos. Ejemplo comentado y sin valores:
[`deploy/portal.env.example`](deploy/portal.env.example). En producción el arranque exige llaves de firma (`Portal__Oidc__SigningKeyFiles__0`)
y rechaza el simulador de Workflow. No despliegue con `seed-demo`.

## Documentación

| Documento | Contenido |
|---|---|
| [docs/diagnostico.md](docs/diagnostico.md) | Fase 1: diagnóstico de SAC, Forms, BRM, IA, BI y Workflow |
| [docs/reutilizacion-sac.md](docs/reutilizacion-sac.md) | Tabla de reutilización (origen, comportamiento, decisión, destino, prueba) |
| [docs/arquitectura.md](docs/arquitectura.md) | Diagrama de componentes, proyectos y modelo de datos |
| [docs/adr/](docs/adr/README.md) | Decisiones de arquitectura |
| [docs/modelo-amenazas.md](docs/modelo-amenazas.md) | Modelo de amenazas STRIDE y riesgos residuales |
| [docs/sso.md](docs/sso.md) | SSO, secuencia OIDC y federación |
| [docs/integraciones.md](docs/integraciones.md) | Guía para conectar microaplicaciones, API de publicaciones, contrato de Workflow |
| [docs/asvs.md](docs/asvs.md) | Autoevaluación OWASP ASVS 5.0.0 nivel 2 (no es certificación) |
| [docs/informe-fases.md](docs/informe-fases.md) | Qué se construyó, qué compila, qué pruebas pasan y qué queda pendiente por fase |
