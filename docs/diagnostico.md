# Fase 1 · Diagnóstico arquitectónico

Revisión hecha en modo lectura sobre las copias locales de los proyectos del ecosistema (diciembre de 2026). Ningún proyecto existente se modificó.
Solo se describen comportamientos comprobados en el código; lo no encontrado se indica como tal.

## SAC Web IA (referencia)

| Aspecto | Comprobado en el código | Archivo de referencia (relativo al repositorio de SAC) |
|---|---|---|
| Backend | .NET 10, API mínima en un solo `Program.cs` (~600 líneas), PostgreSQL con EF Core | `SACWebIA.Server/Program.cs` |
| Autenticación | JWT HS256 con llave simétrica (`Jwt:SigningKey` en user-secrets, ≥ 32 bytes), emisor `SACWebIA`, audiencia `SACWebIA.Client`, vigencia de 8 h o 7 días con "recordarme" | `Program.cs` |
| Contraseñas | `PasswordHasher<AuthUser>` de ASP.NET Identity con rehash al iniciar sesión; longitud mínima 8 | `Program.cs` |
| Roles | Perfil entero (`Customer=1` … `PlatformAdmin=5`) convertido en claim de rol | `Program.cs` |
| Autorización | Comprobaciones de rol escritas en cada endpoint (`is not ("PlatformAdmin" or "SupportLead")`) y tablas `Roles`, `Permissions`, `UserRole`, `RolePermission` filtradas por tenant | `Program.cs` |
| Multi-tenant | Claims `tenant_id` y `company_id` en el JWT | `Program.cs` |
| MFA | Solo existe la bandera `TwoFactorEnabled`; no se encontró verificación de segundo factor | — |
| Bloqueo / auditoría / pruebas | No se encontró bloqueo de cuenta, bitácora de auditoría ni proyecto de pruebas | — |
| CORS | Solo en desarrollo | `Program.cs` |
| Base de datos | Comparte base con otro sistema; las tablas existentes se excluyen de las migraciones | `Program.cs` / migraciones |
| Cliente | Angular 20.3; token en `localStorage`/`sessionStorage`, `authInterceptor` agrega `Bearer`, `authGuard`/`guestGuard`, `app-shell` con barra lateral, login con panel de marca y formulario | `SACWebIA.Client/src/app/...` |
| Estilo visual | Azul marino `#222944`, primario `#00569D` (hover `#00457E`), fondo `#F6F7F9`, borde `#E2E5EC`, texto atenuado `#777987`, fondo de código `#151B2E`, fondo informativo `#E5F1FA` | estilos del cliente |
| Secretos | `appsettings.json` versiona una cadena de conexión con contraseña real (no se reproduce aquí). Se recomienda rotarla y retirarla del historial | `appsettings.json` |

## Otros productos

| Producto | Comprobado | Implicación para el portal |
|---|---|---|
| Studio Forms | .NET 10, Angular 22 + Bootstrap 5.3; tenant por cabecera `X-SF-Tenant`; actor fijo `designer` (sin identidad todavía); eventos de auditoría; paquetes de publicación firmados con Ed25519 | Debe validar tokens del portal (JWKS) y obtener tenant y actor de ellos, no de una cabecera; puede registrar publicaciones con la API del portal |
| Studio BRM | JWT HS256 con llave compartida + llaves de integración `X-Api-Key`; políticas por acción; `FallbackPolicy` autenticada; filtro de tenant en el `DbContext` | Cambiar HS256 compartido por validación RS256 vía JWKS del portal con audiencia propia |
| Studio IA | `TenantResolutionMiddleware` (subdominio, `X-Tenant`, query, ruta); el claim `tid` de la sesión manda y una pista contradictoria da 403; permisos por convención read/write; llaves de servicio | Patrón compatible: el portal emite `tid`; IA debe aceptar el emisor del portal |
| Studio BI | El repositorio solo tiene un README vacío | El portal usa una aplicación de referencia como API de BI (`studio-bi-api`) |
| Studio Workflow | No existe en disco | El portal define el contrato y usa un simulador solo en desarrollo y pruebas |

## Conclusiones

1. SAC aporta el patrón de API mínima, el hash de contraseñas de ASP.NET Identity, el modelo de tablas de permisos por tenant y el lenguaje visual. No aporta un modelo de seguridad reutilizable tal cual: el JWT simétrico en almacenamiento web, la autorización por rol embebida y la ausencia de MFA, bloqueo y auditoría se sustituyen.
2. Los productos usan mecanismos de identidad incompatibles entre sí (cabecera de tenant, actor fijo, HS256 compartido, llaves de API). El portal unifica con OIDC: cada producto recibe tokens RS256 con su propia audiencia y el tenant en `tid`.
3. Studio BI y Studio Workflow no tienen implementación: el portal publica contratos y simuladores, nunca dependencias reales.

La tabla detallada de decisiones está en [reutilizacion-sac.md](reutilizacion-sac.md).
