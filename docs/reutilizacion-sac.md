# Reutilización de SAC Web IA

Criterio: se reutiliza lo comprobado y compatible con ASVS 5.0 nivel 2; se adapta lo útil con cambios; se sustituye lo que no cumple.
No se copió código, configuración, datos, secretos ni migraciones de SAC. Las rutas de origen son relativas al repositorio de SAC.

| Origen (ruta / símbolo) | Comportamiento comprobado | Decisión | Destino en Studio Portal | Prueba |
|---|---|---|---|---|
| `SACWebIA.Server/Program.cs` · API mínima con grupos de rutas | Endpoints agrupados, inyección por parámetro | Reutilizar (patrón) | `src/Studio.Portal.Api/Endpoints/*.cs` | Todas las pruebas de integración |
| `Program.cs` · `PasswordHasher<AuthUser>` con rehash | PBKDF2 de ASP.NET Identity; rehash si cambia el formato | Reutilizar (mecanismo) | `Application/Security/Passwords.cs` (`PasswordHashing`, 210 000 iteraciones SHA-512) | `DomainTests.Exige_longitud_minima…`, `AuthenticationTests` |
| `Program.cs` · longitud mínima 8 | Política débil | Sustituir | `SecurityPolicySettings` (mínimo 15, máximo 128, lista de contraseñas comunes, filtradas opcional) | `DomainTests.Rechaza_contrasenas_comunes…` |
| `Program.cs` · JWT HS256 con `Jwt:SigningKey` | Llave simétrica compartible entre servicios | Sustituir | OpenIddict con RS256 y JWKS; una audiencia por producto (`OpenIddictSetup.cs`) | `AccessScenarioTests.Una_sesion_abre_dos_aplicaciones…` |
| Cliente · token en `localStorage`/`sessionStorage` + `authInterceptor` Bearer | Token accesible por scripts | Sustituir | Sesión BFF en cookie `__Host-portal-session` HttpOnly; sin tokens en el navegador (`PortalSessionAuthentication.cs`) | `AuthenticationTests.Peticiones_mutantes_sin_token_csrf…`, prueba E2E |
| `Program.cs` · rol desde perfil entero | Un rol global por usuario | Sustituir | RBAC con roles por tenant, permisos y alcance (`Domain/Authorization.cs`, `AccessService`) | `AccessScenarioTests` |
| `Program.cs` · comprobaciones `is not ("PlatformAdmin" or "SupportLead")` | Autorización repetida en cada endpoint | Sustituir | `AccessService.EnsureAsync` (denegar por defecto, audita la denegación) | `Disenador_sin_permiso…`, `Administrador_de_tenant_no_modifica…` |
| Tablas `Roles`, `Permissions`, `UserRole`, `RolePermission` filtradas por tenant | Permisos configurables por tenant | Adaptar | `roles`, `permissions`, `role_permissions`, `role_assignments` con llave compuesta `(tenant_id, id)` que impide mezclar tenants | `La_base_impide_asignaciones_entre_tenants` |
| Claims `tenant_id` / `company_id` | El tenant viaja en el token | Adaptar | El tenant activo vive en la sesión del servidor; los tokens de aplicación llevan `tid` y se revalidan en cada canje | `Ana_en_dos_tenants…` |
| `TwoFactorEnabled` sin verificación | Bandera sin uso | Sustituir | TOTP RFC 6238 + códigos de recuperación de un uso, obligatorio para administradores | `Mfa_con_totp_sin_reutilizacion…`, `DomainTests.Coincide_con_los_vectores_del_RFC_6238` |
| Sin bloqueo de cuenta | — | Nuevo | `ThrottleService` (cuenta, IP, tenant) con política versionada | `Bloqueo_tras_intentos_fallidos…` |
| Sin auditoría | — | Nuevo | `audit_events` encadenada con hash e inmutable por disparador | `Auditoria_encadenada_inmutable…` |
| CORS solo en desarrollo | Mismo origen en producción | Reutilizar (decisión) | Sin CORS: el cliente se sirve desde el mismo origen | Revisión de `Program.cs` |
| Base compartida con exclusión de tablas en migraciones | Acoplamiento con otro sistema | Sustituir | Base y esquema propios (`portal`), migraciones completas | `Las_migraciones_crean_el_esquema_portal` |
| `appsettings.json` con cadena de conexión versionada | Secreto en el repositorio | Sustituir | Sin secretos en archivos; variables de entorno o user-secrets; `deploy/portal.env.example` sin valores | Revisión del repositorio |
| Cliente · `authGuard` / `guestGuard` | Protección de rutas en el cliente | Adaptar | `sessionGuard` y `permissionGuard` (solo ocultan; el servidor decide) | Prueba E2E (usuario final redirigido) |
| Cliente · `app-shell` con barra lateral | Navegación principal | Adaptar | `src/Studio.Portal.Web/src/app/shell/shell.ts` (responsive, saltar al contenido) | Prueba E2E (escritorio y móvil) |
| Cliente · login con panel de marca y formulario | Diseño de acceso | Adaptar | `auth/auth-layout.ts` | Prueba E2E (captura `01-login.png`) |
| Paleta (`#222944`, `#00569D`, `#00457E`, `#F6F7F9`, `#E2E5EC`, `#777987`, `#151B2E`, `#E5F1FA`) | Identidad visual | Reutilizar | `src/Studio.Portal.Web/src/styles.scss` | Prueba E2E (capturas) |
| Cliente · `configuration` (pestañas Usuarios y Roles y permisos: filtros, tabla paginada, diálogos Roles y Permisos) | Administración de identidad | Adaptar | `admin/members.ts` (Usuarios: crear, editar, roles, acceso efectivo, suspender, reenviar invitación, retirar) y `admin/roles.ts` (Roles, matriz de Permisos y Grupos); `admin/paging.ts` | `RbacAdministrationTests`, verificación manual en el navegador |
| `POST /configuration/identity/users` con contraseña inicial fijada por el administrador | Alta directa con contraseña conocida por quien la crea | Sustituir | "Crear usuario" envía una invitación de un solo uso; la persona define su contraseña (`MembershipService.InviteAsync`, `ResendInvitationAsync`) | `Editar_nombre_y_reenviar_invitacion` |
| `POST /configuration/identity/user-roles` (reemplaza el conjunto de roles) | Asignación múltiple de roles | Adaptar | `PUT /api/v1/admin/members/{id}/roles` (`RoleService.SetMemberRolesAsync`): conserva asignaciones acotadas y de grupo, impide autoasignación y escalamiento, protege al último administrador | `Administrador_define_los_roles…`, `Nadie_cambia_sus_propios_roles…` |
| `POST /configuration/identity/role-permissions` | Matriz rol-permiso | Adaptar | `PUT /api/v1/admin/roles/{id}` con catálogo estable de permisos; eliminación solo de roles sin asignaciones (`DELETE /roles/{id}`) | `Rol_en_uso_no_se_elimina…` |
| Grupos de soporte (`support-groups`) | Agrupar personas | Adaptar | Grupos con roles heredados y vínculo opcional a grupos del proveedor corporativo (`/api/v1/admin/groups`) | `Grupo_otorga_roles…` |
| Tickets, SLA, casos, clientes, integración con el sistema que comparte la base | Dominio de soporte | Excluir | — | — |
