# OWASP ASVS 5.0.0 · nivel 2 (autoevaluación)

Fuente oficial verificada: `OWASP_Application_Security_Verification_Standard_5.0.0_en.csv` del lanzamiento `v5.0.0_release` del repositorio OWASP/ASVS (345 requisitos). Todos los identificadores de esta tabla se comprobaron contra ese archivo.

**Esto no es una certificación ni una declaración de cumplimiento total.** Es una autoevaluación de los capítulos aplicables (V2.4, V3, V4.1, V6–V10, V11.4–11.5, V13.3–13.4, V14.3, V16). Capítulos no evaluados: V1, V2.1–2.3, V5 (no hay carga de archivos), V12 (TLS lo termina la infraestructura), V15 y V17. Debe complementarse con revisión manual y pruebas de penetración.

Resumen: 101 cumple · 17 parcial · 3 pendiente · 11 no aplica.

| ID | Nivel | Requisito (resumen) | Estado | Evidencia / observación |
|---|---|---|---|---|
| V2.4.1 | L2 | Controles anti-automatización | Parcial | Límite de tasa en autenticación e instalación; no hay límites por función de negocio |
| V3.3.1 | L1 | Cookies con Secure y prefijo | Cumple | `__Host-portal-session`, `__Host-portal-mfa`, `__Host-portal-af`, `XSRF-TOKEN` Secure |
| V3.3.2 | L2 | SameSite según propósito | Cumple | Sesión Lax (necesaria para SSO por redirección); XSRF Strict |
| V3.3.3 | L2 | Prefijo __Host- | Parcial | Sesión, desafío MFA y antifalsificación usan `__Host-`; `XSRF-TOKEN` no (lo lee Angular) |
| V3.3.4 | L2 | HttpOnly en cookies de sesión | Cumple | `SessionCookies` |
| V3.4.1 | L1 | HSTS | Cumple | `UseHsts` fuera de desarrollo |
| V3.4.2 | L1 | CORS fijo | Cumple | Sin CORS: mismo origen |
| V3.4.3 | L2 | Content-Security-Policy | Cumple | `SecurityHeadersMiddleware` (`script-src 'self'`, `object-src 'none'`); `style-src` admite `'unsafe-inline'` por estilos de componentes |
| V3.4.4 | L2 | nosniff | Cumple | `SecurityHeadersMiddleware`; prueba `Respuestas_incluyen_cabeceras_de_seguridad` |
| V3.4.5 | L2 | Referrer-Policy | Cumple | `no-referrer` |
| V3.4.6 | L2 | frame-ancestors | Cumple | `frame-ancestors 'none'` |
| V3.5.1 | L1 | Defensa CSRF sin depender de preflight | Cumple | Doble envío con `X-XSRF-TOKEN`; prueba `Peticiones_mutantes_sin_token_csrf…` |
| V3.5.3 | L1 | Métodos HTTP adecuados | Cumple | Cambios solo con POST/PUT/DELETE |
| V3.5.4 | L2 | Aplicaciones en hosts distintos | Parcial | Portal y productos en orígenes distintos por diseño; depende del despliegue |
| V3.5.5 | L2 | postMessage | No aplica | El cliente no usa postMessage |
| V4.1.1 | L1 | Content-Type correcto | Cumple | Respuestas JSON/CSV tipadas por ASP.NET Core |
| V4.1.3 | L2 | Cabeceras de intermediarios | Parcial | `ForwardedHeaders` solo de `Portal:KnownProxies`; requiere configurar el proxy real |
| V6.1.1 | L1 | Documentar controles contra ataques de credenciales | Cumple | `docs/modelo-amenazas.md` T1 |
| V6.1.2 | L2 | Lista de palabras de contexto | Parcial | Lista de contraseñas comunes + palabras del producto; falta lista por tenant |
| V6.1.3 | L2 | Documentar vías de autenticación | Cumple | `docs/sso.md` |
| V6.2.1 | L1 | Mínimo 8 (15 recomendado) | Cumple | Mínimo 15 por política |
| V6.2.2 | L1 | El usuario puede cambiar su contraseña | Cumple | `POST /api/v1/me/password` |
| V6.2.3 | L1 | Cambio exige contraseña actual y nueva | Cumple | `AuthService.ChangePasswordAsync` |
| V6.2.4 | L1 | Rechazo de las 3000 más comunes | Cumple | Lista de 10 000 contraseñas comunes; `DomainTests.Rechaza_contrasenas_comunes…` |
| V6.2.5 | L1 | Sin reglas de composición | Cumple | `PasswordPolicy` |
| V6.2.6 | L1 | Campos type=password | Cumple | Cliente Angular |
| V6.2.7 | L1 | Permitir pegar y gestores | Cumple | Sin bloqueos; `autocomplete` correcto |
| V6.2.8 | L1 | Sin truncar ni transformar | Cumple | `DomainTests.No_trunca_contrasenas_largas…` |
| V6.2.9 | L2 | Admite 64 o más | Cumple | Máximo 128 |
| V6.2.10 | L2 | Sin rotación periódica | Cumple | No existe vencimiento por tiempo |
| V6.2.11 | L2 | Usar la lista de contexto | Parcial | Ver V6.1.2 |
| V6.2.12 | L2 | Contraseñas filtradas | Parcial | Pwned Passwords con k-anonimato configurable; desactivado en desarrollo y pruebas |
| V6.3.1 | L1 | Controles contra fuerza bruta | Cumple | `ThrottleService`; prueba `Bloqueo_tras_intentos_fallidos…` |
| V6.3.2 | L1 | Sin cuentas por defecto | Cumple | Primer administrador con token de un uso (`bootstrap`) |
| V6.3.3 | L2 | MFA o combinación | Parcial | MFA obligatorio para administradores; para usuarios finales es configurable (`MfaRequiredForAll`) |
| V6.3.4 | L2 | Sin vías no documentadas | Cumple | `docs/sso.md` |
| V6.4.1 | L1 | Códigos iniciales aleatorios y con vencimiento | Cumple | Invitaciones e instalación con tokens de 256 bits, hash, vencimiento |
| V6.4.2 | L1 | Sin preguntas secretas | Cumple | No existen |
| V6.4.3 | L2 | Recuperación sin saltar MFA | Cumple | La recuperación cambia la contraseña; el inicio de sesión sigue exigiendo TOTP |
| V6.4.4 | L2 | Pérdida de factor con verificación de identidad | Pendiente | Restablecimiento de MFA por administrador sin proceso de verificación definido |
| V6.5.1 | L2 | TOTP y códigos de un uso | Cumple | `MfaLastUsedStep`; prueba `Mfa_con_totp_sin_reutilizacion…` |
| V6.5.2 | L2 | Hash de secretos de búsqueda | Cumple | Códigos de recuperación con hash |
| V6.5.3 | L2 | CSPRNG para semillas y códigos | Cumple | `RandomNumberGenerator` |
| V6.5.4 | L2 | Entropía mínima | Cumple | Códigos de recuperación de 10 caracteres aleatorios |
| V6.5.5 | L2 | Vigencia definida | Cumple | TOTP de 30 s; desafío MFA de 5 min |
| V6.6.1 | L2 | OTP por SMS/teléfono | No aplica | No se ofrece |
| V6.6.2 | L2 | OOB ligado a la solicitud | No aplica | No hay OOB; enlaces de recuperación ligados al usuario y de un uso |
| V6.6.3 | L2 | Límite de intentos OOB | No aplica | — |
| V6.8.1 | L2 | No suplantar vía otro IdP | Cumple | Identidad por emisor + sujeto; prueba `Identidad_social_con_el_mismo_correo…` |
| V6.8.2 | L2 | Validar firma de aserciones | Cumple | `ExternalOidcClient` valida el ID Token con las llaves del emisor |
| V6.8.3 | L2 | SAML de un uso | No aplica | SAML no implementado |
| V6.8.4 | L2 | Fuerza/método del IdP | Cumple | `RequiredAcr` por proveedor y `amr` para MFA |
| V7.1.1 | L2 | Documentar tiempos de sesión | Cumple | `docs/adr/0003-sesion-bff.md`, política |
| V7.1.2 | L2 | Documentar sesiones concurrentes | Cumple | Límite por política (5) que cierra la más antigua |
| V7.1.3 | L2 | Documentar sistemas de sesión federados | Cumple | `docs/sso.md` |
| V7.2.1 | L1 | Verificación en el backend | Cumple | `PortalSessionHandler` |
| V7.2.2 | L1 | Tokens dinámicos | Cumple | Cookie opaca aleatoria |
| V7.2.3 | L1 | Tokens de referencia únicos con CSPRNG | Cumple | 256 bits, guardado con hash |
| V7.2.4 | L1 | Nuevo token al autenticar | Cumple | Rotación en login, MFA y cambio de tenant |
| V7.3.1 | L2 | Expiración por inactividad | Cumple | 30 min por defecto |
| V7.3.2 | L2 | Duración absoluta | Cumple | 8 h por defecto |
| V7.4.1 | L1 | La sesión terminada no se reutiliza | Cumple | Prueba `Cierre_global_revoca_sesiones…` |
| V7.4.2 | L1 | Cerrar sesiones al deshabilitar la cuenta | Parcial | Usuario deshabilitado o sello cambiado invalida en la siguiente petición; suspender una membresía quita el contexto del tenant |
| V7.4.3 | L2 | Opción de cerrar otras sesiones tras cambiar factor | Cumple | Cambio de contraseña cierra las demás; recuperación cierra todas |
| V7.4.4 | L2 | Cierre de sesión visible | Cumple | Botón Salir en la barra superior |
| V7.4.5 | L2 | Administrador puede terminar sesiones | Pendiente | No hay endpoint de administración para cerrar sesiones de otro usuario |
| V7.5.1 | L2 | Reautenticación para cambios sensibles | Cumple | `EnsureRecentAuthenticationAsync` (428) en política, MFA, vínculo de IdP, estado de tenant |
| V7.5.2 | L2 | Ver y cerrar sesiones propias | Cumple | `/api/v1/me/sessions` |
| V7.6.1 | L2 | Sesión entre RP e IdP documentada | Cumple | `docs/sso.md` |
| V7.6.2 | L2 | Crear sesión requiere acción del usuario | Parcial | Clientes de primera parte con consentimiento implícito (ver V10.7) |
| V8.1.1 | L1 | Documentar reglas de autorización | Cumple | `docs/adr/0005-rbac-con-alcance.md` |
| V8.2.1 | L1 | Acceso por función con permisos explícitos | Cumple | `AccessService.EnsureAsync`, denegar por defecto |
| V8.2.2 | L1 | Acceso por dato (IDOR) | Cumple | Tenant desde la sesión; pruebas de aislamiento |
| V8.3.1 | L1 | Autorización en capa confiable | Cumple | Servidor; el cliente solo oculta |
| V8.4.1 | L2 | Controles entre tenants | Cumple | Llaves compuestas y filtros; `La_base_impide_asignaciones_entre_tenants` |
| V9.1.1 | L1 | Validar firma de tokens | Cumple | OpenIddict y JwtBearer |
| V9.1.2 | L1 | Lista de algoritmos | Cumple | El portal firma con RS256; la app de referencia fija `ValidAlgorithms = [RS256]` (cada producto debe hacer lo mismo) |
| V9.1.3 | L1 | Llaves de fuentes confiables | Cumple | JWKS del emisor configurado |
| V9.2.1 | L1 | Ventana de validez | Cumple | Acceso 5 min |
| V9.2.2 | L2 | Tipo y propósito del token | Cumple | OpenIddict distingue tipos de token |
| V9.2.3 | L2 | Audiencia | Cumple | Prueba `Una_sesion_abre_dos_aplicaciones…` |
| V9.2.4 | L2 | Audiencia única con la misma llave | Cumple | Una audiencia por producto |
| V10.1.1 | L2 | Tokens solo a quien los necesita | Cumple | BFF: el navegador no recibe tokens |
| V10.1.2 | L2 | Valores ligados al flujo | Cumple | PKCE, state, nonce |
| V10.2.1 | L2 | CSRF en el flujo de código | Cumple | state + PKCE en cliente de referencia y en federación |
| V10.2.2 | L2 | Mix-up con varios AS | Parcial | Parámetro `iss` en la respuesta; cada proveedor externo tiene su callback lógico por `state` |
| V10.3.1 | L2 | Audiencia en el servidor de recursos | Cumple | App de referencia |
| V10.3.2 | L2 | Autorización por claims delegados | Cumple | Política `api` exige `tid` y `perm` |
| V10.3.3 | L2 | Usuario por sub (+iss) | Cumple | `sub` estable del portal |
| V10.3.4 | L2 | Fuerza de autenticación en el recurso | Parcial | `amr` disponible; la app de referencia no lo exige |
| V10.4.1 | L1 | Redirecciones exactas | Cumple | OpenIddict compara URIs registradas |
| V10.4.2 | L1 | Código de un uso | Cumple | OpenIddict |
| V10.4.3 | L1 | Código de corta vida | Cumple | 2 minutos |
| V10.4.4 | L1 | Solo concesiones necesarias | Cumple | Web: código + refresh; servicio: client_credentials |
| V10.4.5 | L1 | Replay de refresh en clientes públicos | No aplica | Solo clientes confidenciales |
| V10.4.6 | L2 | PKCE obligatorio | Cumple | `RequireProofKeyForCodeExchange` |
| V10.4.7 | L2 | Registro dinámico | No aplica | No existe |
| V10.4.8 | L2 | Expiración absoluta de refresh | Parcial | 8 h por token; la renovación revalida la sesión (8 h absolutas), sin límite propio del refresh |
| V10.4.9 | L2 | Revocar refresh por el usuario | Cumple | Cierre global y revocación de sesión revocan tokens |
| V10.4.10 | L2 | Autenticar clientes confidenciales | Cumple | Secreto de cliente |
| V10.4.11 | L2 | Solo alcances necesarios | Cumple | Permisos de alcance por cliente |
| V10.5.1 | L2 | Replay de ID Token (nonce) | Cumple | Federación y app de referencia validan nonce |
| V10.5.2 | L2 | Usuario por sub | Cumple | `external_identities` por emisor + sujeto |
| V10.5.3 | L2 | Metadatos del AS | Cumple | Emisor fijo configurado |
| V10.5.4 | L2 | Audiencia del ID Token | Cumple | Validación estándar |
| V10.5.5 | L2 | Back-channel logout | No aplica | No implementado |
| V10.6.1 | L2 | Modos de respuesta permitidos | Cumple | Solo `code` |
| V10.6.2 | L2 | Logout forzado | Parcial | `/connect/endsession` cierra la sesión sin pedir confirmación |
| V10.7.1 | L2 | Consentimiento por solicitud | No aplica | Decisión: solo clientes de primera parte registrados por plataforma (consentimiento implícito) |
| V10.7.2 | L2 | Información del consentimiento | No aplica | Ver V10.7.1 |
| V10.7.3 | L2 | Revisar y revocar consentimientos | No aplica | Ver V10.7.1 |
| V11.4.1 | L1 | Funciones hash aprobadas | Cumple | SHA-256/512, HMAC-SHA1 solo en TOTP (RFC 6238) |
| V11.4.2 | L2 | KDF para contraseñas | Cumple | PBKDF2-HMAC-SHA512, 210 000 iteraciones |
| V11.5.1 | L2 | CSPRNG | Cumple | `RandomNumberGenerator` en tokens y códigos |
| V13.3.1 | L2 | Gestión de secretos | Parcial | Sin secretos en el repositorio; producción debe usar un almacén (Key Vault u otro) |
| V13.4.1 | L1 | Sin metadatos de control de versiones | Cumple | Solo se publica `wwwroot` compilado |
| V13.4.2 | L2 | Sin depuración en producción | Cumple | Endpoints de desarrollo y simulador bloqueados fuera de Development/Testing |
| V13.4.5 | L2 | Documentación no expuesta | Parcial | `/openapi/v1.json` está publicado; restringirlo en producción si no se desea |
| V14.3.1 | L1 | Limpiar datos al terminar la sesión | Cumple | Recarga completa al cambiar de organización y al salir |
| V14.3.2 | L2 | no-store | Cumple | `Cache-Control: no-store` en `/api` y `/connect` |
| V14.3.3 | L2 | Sin datos sensibles en almacenamiento web | Cumple | El cliente no usa localStorage/sessionStorage |
| V16.2.1 | L2 | Metadatos de registro | Cumple | Quién, qué, cuándo, IP, correlación |
| V16.2.2 | L2 | Tiempo UTC | Cumple | `TimeProvider` en UTC |
| V16.3.1 | L2 | Registrar autenticación | Cumple | Éxitos, fallos, bloqueo, MFA, recuperación |
| V16.3.2 | L2 | Registrar autorización fallida | Cumple | `AccessService.EnsureAsync` audita la denegación |
| V16.3.3 | L2 | Eventos de seguridad documentados | Cumple | `AuditActions` |
| V16.4.1 | L2 | Codificación contra inyección en registros | Parcial | Registro estructurado; CSV neutraliza fórmulas |
| V16.4.2 | L2 | Registros protegidos | Cumple | Cadena de hash + disparador |
| V16.4.3 | L2 | Envío a sistema separado | Pendiente | Sin exportación a SIEM |
| V16.5.1 | L2 | Mensajes de error genéricos | Cumple | `AppExceptionHandler`; prueba Angular `problemMessage` |
| V16.5.2 | L2 | Fallo seguro ante dependencias externas | Cumple | Prueba `Workflow_caido…` |
| V16.5.3 | L2 | Sin fail-open | Cumple | Autorización deniega por defecto |

## Pendientes prioritarios

1. V7.4.5: endpoint de administración para cerrar sesiones de un usuario (y hacerlo al suspender su membresía).
2. V6.4.4: procedimiento de restablecimiento de MFA con verificación de identidad.
3. V16.4.3: envío de auditoría a un sistema separado (SIEM).
4. V13.3.1: almacén de secretos para llaves de firma y secretos de cliente en producción.
