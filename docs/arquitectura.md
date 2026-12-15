# Arquitectura

## Componentes

```mermaid
flowchart LR
  subgraph Navegador
    UI[Studio.Portal.Web<br/>Angular 22]
  end
  subgraph Portal[Studio Portal]
    API[Studio.Portal.Api<br/>API mínima + BFF]
    OIDC[OpenIddict<br/>/connect/*]
    APP[Application<br/>servicios y reglas]
    DOM[Domain]
    INF[Infrastructure<br/>EF Core, adaptadores]
  end
  DB[(PostgreSQL<br/>esquema portal)]
  IDP[IdP externos<br/>OIDC / Entra / AD FS / Google / Microsoft]
  PROD[Apps de producto<br/>Forms, BI, BRM, IA]
  WF[Studio Workflow<br/>contrato / simulador]
  UI -- cookie HttpOnly + CSRF --> API
  API --> APP --> DOM
  API --> OIDC
  APP --> INF --> DB
  OIDC --> DB
  INF -- OIDC + PKCE --> IDP
  PROD -- Authorization Code + PKCE / client_credentials --> OIDC
  PROD -- JWKS --> OIDC
  PROD -- API de publicaciones --> API
  INF -- HTTPS con tiempo límite --> WF
```

## Proyectos

| Proyecto | Responsabilidad |
|---|---|
| `src/Studio.Portal.Domain` | Entidades, catálogo de permisos, plantillas de roles, política de seguridad y sus límites |
| `src/Studio.Portal.Application` | Servicios: autenticación, sesiones, acceso, roles, membresías, tenants, catálogo, publicaciones, inicio, auditoría, federación, Workflow |
| `src/Studio.Portal.Infrastructure` | `PortalDbContext`, migraciones, sembrado, auditoría encadenada, correo, protección de secretos, sondas SSRF-seguras, cliente OIDC externo, Workflow |
| `src/Studio.Portal.Api` | Endpoints, autenticación por sesión, CSRF, cabeceras, OpenIddict, comandos `migrate`, `bootstrap`, `seed-demo` |
| `src/Studio.Portal.Web` | Cliente Angular (se compila en `Api/wwwroot`) |
| `samples/Studio.Portal.SampleApp` | Aplicación de producto de referencia (BFF + API) |
| `tests/*` | Pruebas unitarias, de integración (PostgreSQL real) y prueba de humo E2E |

## Modelo de datos (esquema `portal`)

- Tenencia: `tenants`, `tenant_domains`, `tenant_environments`, `tenant_products`.
- Identidad: `users`, `external_identities`, `memberships`, `groups`, `group_members`, `platform_roles`, `identity_providers`.
- Autorización: `permissions`, `roles`, `role_permissions`, `role_assignments` (llaves compuestas `(tenant_id, id)`; una asignación es de miembro **o** de grupo).
- Sesión: `sessions`, `one_time_tokens` (solo hashes), `mfa_recovery_codes`, `login_throttles`.
- Política: `policy_versions` (base y por tenant).
- Catálogo: `products`, `product_tools`, `product_destinations`, `applications`, `publications`, `publication_versions`, `favorites`, `recents`, `service_clients`.
- Auditoría: `audit_events` (cadena de hash, disparador de inmutabilidad).
- OpenIddict (`open_iddict_*`) y Data Protection (`data_protection_keys`) en el mismo esquema.

## Flujo de una petición autenticada

1. `PortalSessionHandler` lee la cookie, busca el hash, valida inactividad, duración absoluta, estado del usuario, sello de seguridad, tenant y membresía.
2. La política `session` exige MFA completo; `session-partial` permite solo `/me`, inscripción MFA y cierre de sesión.
3. `CsrfMiddleware` valida el token en métodos no seguros bajo `/api` (excepto la API de publicaciones con Bearer).
4. El servicio llama a `AccessService` con el tenant de la sesión; toda denegación queda auditada.
