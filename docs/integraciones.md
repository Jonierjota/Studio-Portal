# Integraciones

## Conectar una microaplicación

Ejemplo completo y ejecutable: `samples/Studio.Portal.SampleApp` (perfiles `forms` y `bi` en `Properties/launchSettings.json`).

1. **Registrar el cliente en el portal** (plataforma). En `Portal:Oidc:Clients` (variables de entorno o almacén de secretos, nunca el repositorio):
   ```json
   { "ClientId": "forms-web", "Type": "web", "ProductKey": "studio-forms",
     "RedirectUris": ["https://forms.ejemplo.co/signin-oidc"], "PostLogoutRedirectUris": ["https://forms.ejemplo.co/"],
     "Scopes": ["forms.api", "offline_access"] }
   ```
   El secreto va en `Portal__Oidc__Clients__0__Secret`. Al arrancar (o con `migrate`) el portal registra el cliente y su vínculo con el producto.
2. **Registrar el destino** del producto por ambiente (`POST /api/v1/platform/catalog/destinations`, solo HTTPS) y marcar el producto como **Verificado** cuando su API valide los tokens del portal (`PUT /api/v1/platform/catalog/products/{key}/security`).
3. **En la aplicación (BFF)**: OpenID Connect con `ResponseType=code`, `UsePkce=true`, cliente confidencial, alcance `openid profile email offline_access <producto>.api`; la sesión de la app vive en su propia cookie HttpOnly. No reenvíe tokens al navegador.
4. **En la API del producto**: `JwtBearer` con `Authority` = origen del portal, `Audience` = `<producto>-api` (p. ej. `studio-forms-api`), `MapInboundClaims=false`, y una política que exija `tid` y el permiso (`perm`). Tome el tenant **solo** de `tid` (no de cabeceras ni de la URL) y el usuario de `sub`.
5. **Operaciones críticas**: además de validar el JWT, consulte `/connect/introspect` con las credenciales del cliente para detectar revocaciones inmediatas (ver `/api/critical` en la app de referencia).

### Claims

| Claim | Contenido |
|---|---|
| `sub` | Identificador estable del usuario en el portal |
| `tid` | Clave del tenant activo |
| `perm` | Permisos del usuario para el producto del cliente (p. ej. `forms.submit`) |
| `sid` | Sesión del portal que respalda el token |
| `amr` | Métodos de autenticación (`pwd`, `otp`, `fed`, `mfa`…) |
| `aud` | Recurso del producto (`studio-forms-api`, `studio-bi-api`, `studio-brm-api`, `studio-workflow-api`, `studio-ia-api`) |

## API de publicaciones v1

Autenticación: `client_credentials` con alcance `portal.publications`; el cliente debe estar vinculado a un producto (tipo `service`). Documento OpenAPI: `/openapi/v1.json`.

| Método | Ruta | Uso |
|---|---|---|
| `POST` | `/api/v1/publications` | Registra una versión. Idempotente: mismo contenido → `200`; nueva → `201`; misma versión con contenido distinto → `409` |
| `GET` | `/api/v1/publications?tenantKey=` | Publicaciones del producto en un tenant |
| `GET` | `/api/v1/publications/{tenant}/{ambiente}/{producto}/{recurso}` | Consulta |
| `POST` | `…/{recurso}/retire` | Retira: deja de mostrarse y de lanzarse |
| `POST` | `…/{recurso}/rollback` | Vuelve a una versión registrada (`{ "version": "1.0.0" }`) |

```json
{ "tenantKey": "demo-a", "environment": "test", "applicationKey": "vacaciones", "productKey": "studio-forms",
  "resourceKey": "solicitud-vacaciones", "version": "1.1.0", "title": "Solicitar vacaciones",
  "destinationKey": "forms-runtime-test", "relativePath": "/forms/solicitud-vacaciones", "requiredPermission": "forms.submit" }
```

Reglas: el `productKey` debe coincidir con el producto del cliente; el producto debe estar habilitado en el tenant; el destino debe ser del mismo producto y ambiente; la ruta debe ser relativa y segura; el permiso debe existir y pertenecer al producto. Una versión nueva conserva el identificador de la publicación, de modo que favoritos y recientes se mantienen.

## Contrato esperado de Studio Workflow

Studio Workflow aún no existe. El portal llama (con tiempo límite de 4 s) a:

| Método | Ruta | Respuesta |
|---|---|---|
| `GET` | `/api/v1/tenants/{tenant}/tasks?assignee={sub}&status=pending` | `WorkflowTask[]` |
| `GET` | `/api/v1/tenants/{tenant}/tasks/{id}` | `WorkflowTask` o `404` |
| `POST` | `/api/v1/tenants/{tenant}/tasks/{id}/approve` | Cuerpo `{ "subject", "expectedRevision" }`; Workflow debe revalidar responsable y revisión |

`WorkflowTask`: `id, tenantKey, title, processName, assigneeSubject, status, revision, createdAt, dueAt, openPath`.
El portal vuelve a consultar la tarea antes de aprobar y responde `409 TASK_CHANGED` si cambió. Si Workflow no responde, la bandeja muestra "no disponible" y el resto del portal sigue funcionando. En desarrollo y pruebas se usa `WorkflowSimulator` (`Portal:Workflow:Mode=Simulator`), que el arranque rechaza en producción.

## Cambios necesarios en los productos existentes

No se modificó ningún repositorio existente. Estos cambios quedan como trabajo de cada producto:

| Producto | Cambio |
|---|---|
| Studio Forms | Reemplazar la cabecera `X-SF-Tenant` y el actor fijo `designer` por `tid` y `sub` del token; validar audiencia `studio-forms-api` y permisos `forms.*`; publicar con la API de publicaciones |
| Studio BRM | Reemplazar la validación HS256 con llave compartida por RS256 vía JWKS del portal y audiencia `studio-brm-api`; mantener `X-Api-Key` solo para integraciones máquina a máquina o migrarlas a `client_credentials` |
| Studio IA | Aceptar el emisor del portal; mapear `tid` a su resolución de tenant (ya prioriza el claim de la sesión); audiencia `studio-ia-api` |
| Studio BI | Al construirse, seguir la app de referencia (`studio-bi-api`, `bi.view`/`bi.design`/`bi.publish`) |
| Studio Workflow | Implementar el contrato anterior y validar tokens del portal |
| SAC Web IA | No se integra en esta fase. Recomendación: rotar la credencial de base de datos versionada en su `appsettings.json` |
