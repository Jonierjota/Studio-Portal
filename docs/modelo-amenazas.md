# Modelo de amenazas (STRIDE)

Alcance: portal (cliente Angular, API, servidor OIDC, PostgreSQL), aplicaciones de producto que consumen tokens, proveedores de identidad externos y Studio Workflow.
Activos: credenciales, sesiones, tokens, llaves de firma, asignaciones de roles, política de seguridad, publicaciones, auditoría.

## Fronteras de confianza

1. Navegador ↔ portal (Internet). 2. Portal ↔ PostgreSQL. 3. Aplicaciones de producto ↔ portal (OIDC, API de publicaciones). 4. Portal ↔ IdP externos. 5. Portal ↔ Workflow y destinos registrados (salida HTTP).

| # | Amenaza | STRIDE | Control | Evidencia |
|---|---|---|---|---|
| T1 | Relleno de credenciales / fuerza bruta | S | Mensaje genérico, contraseña ficticia para usuarios inexistentes, contadores por cuenta, IP y tenant, bloqueo temporal, límite de tasa `auth`, demora progresiva | `Bloqueo_tras_intentos_fallidos…` |
| T2 | Robo de sesión por XSS | S/I | Cookie HttpOnly `__Host-`, CSP `script-src 'self'`, sin tokens en almacenamiento web, Angular escapa por defecto, QR como imagen `data:` | Prueba E2E sin errores CSP |
| T3 | CSRF sobre la API de sesión | T | Doble envío (cookie `XSRF-TOKEN` + cabecera), SameSite, métodos no seguros para cambios | `Peticiones_mutantes_sin_token_csrf…` |
| T4 | Fijación de sesión | S | Token nuevo al iniciar sesión, completar MFA, cambiar de tenant | `SessionService.RotateAsync` |
| T5 | Escalamiento de privilegios por un administrador | E | Sin cambios sobre uno mismo; permisos administrativos solo por quien ya los tiene; último administrador protegido | `Administrador_no_se_eleva…` |
| T6 | Acceso cruzado entre tenants (IDOR) | I/E | Tenant desde la sesión del servidor; consultas filtradas; llaves compuestas en base; refresh revalida tenant activo | `Administrador_de_tenant_no_modifica…`, `La_base_impide…`, `Ana_en_dos_tenants…` |
| T7 | Reutilizar un token de una app en otra | S/E | Audiencia por producto; la API valida audiencia, emisor, firma, vigencia, `tid` y permiso | `Una_sesion_abre_dos_aplicaciones…` |
| T8 | Robo del código de autorización | S | PKCE S256 obligatorio, redirecciones exactas, código de 2 min y un uso, clientes confidenciales | Configuración `OpenIddictSetup` |
| T9 | Redirección abierta tras login | S | `safeReturnUrl` acepta solo rutas relativas; `/connect/*` solo del mismo origen | Prueba unitaria Angular |
| T10 | Toma de cuenta por IdP social con el mismo correo | S | Identidad por emisor + sujeto; sin vínculo previo solo entra por invitación, vínculo explícito o dominio verificado sin cuenta existente | `Identidad_social_con_el_mismo_correo…` |
| T11 | Repetición del callback externo | S | `state` de un uso (hash), `nonce`, PKCE con el IdP | Mismo caso de prueba |
| T12 | Abuso de recuperación | S | Respuesta idéntica exista o no la cuenta, límite por hora, enlace de 15 min y un uso, invalida enlaces anteriores, revoca sesiones y notifica | `Recuperacion_de_un_solo_uso…` |
| T13 | Reutilización de TOTP o códigos de recuperación | S | Último paso usado guardado; códigos con hash y uso único; intentos limitados por desafío | `Mfa_con_totp_sin_reutilizacion…` |
| T14 | Producto publica en nombre de otro o en un tenant ajeno | T/E | Producto del llamador por vinculación del cliente; tenant y producto habilitados; destino del mismo producto y ambiente; permiso del catálogo | `Registro_duplicado…` |
| T15 | SSRF al probar destinos o llamar a Workflow | I | Solo HTTPS, bloqueo de IP privadas/locales en el `ConnectCallback`, sin redirecciones, tiempo límite | `DomainTests.Detecta_direcciones_privadas` |
| T16 | Manipulación o borrado de auditoría | R/T | Cadena de hash, disparador que bloquea `UPDATE`/`DELETE` | `Auditoria_encadenada_inmutable…` |
| T17 | Secretos en registros | I | Detalles saneados; nunca se registran contraseñas, códigos, tokens ni secretos de cliente | Mismo caso de prueba |
| T18 | Inyección de fórmulas en CSV | T | Prefijo `'` en celdas que empiezan con `= + - @` | `Exportacion_csv…` |
| T19 | Caída de Workflow bloquea el portal | D | Tiempo límite, estado "no disponible", el resto sigue | `Workflow_caido…` |
| T20 | Aprobar una tarea reasignada | E | Reconsulta y exige mismo responsable y revisión | `Tarea_reasignada…` |
| T21 | Tenant suspendido sigue operando | E | La sesión pierde el contexto, se revocan tokens de apps, el canje se rechaza | `Suspension_del_tenant…` |
| T22 | Robo de llaves de firma | S | Llaves en archivos PEM fuera del repositorio (en producción: almacén de secretos); Data Protection en base | Pendiente: rotación automatizada |
| T23 | Simulador en producción | E | El arranque falla si el simulador se configura en producción; endpoints de desarrollo solo con el simulador | `ServiceCollectionExtensions` |

## Riesgos residuales

- Permisos retirados siguen en tokens de acceso vigentes hasta 5 minutos (mitigado con introspección en operaciones críticas).
- No hay detección de anomalías ni envío de auditoría a un sistema externo (ASVS V16.4.3).
- SAML 2.0 y Negotiate no están implementados.
- La rotación de llaves de firma y de secretos de cliente es manual.
