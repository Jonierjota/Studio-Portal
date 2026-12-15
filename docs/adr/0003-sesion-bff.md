# ADR 0003 · Sesión del portal en el servidor (BFF), sin tokens en el navegador

- Estado: aceptada
- Contexto: SAC guarda el JWT en almacenamiento web; el prompt maestro prohíbe tokens en URL, almacenamiento web o mensajes entre ventanas.
- Decisión: cookie opaca `__Host-portal-session` (HttpOnly, Secure, SameSite=Lax) cuyo hash se guarda en `sessions`. Inactividad, duración absoluta, límite de sesiones y sello de seguridad se validan en cada petición. CSRF de doble envío (`XSRF-TOKEN` + cabecera `X-XSRF-TOKEN`). SameSite=Lax permite que `/connect/authorize` reconozca la sesión cuando una aplicación redirige al portal.
- Consecuencias: revocación inmediata; el cliente debe pedir `GET /api/v1/auth/csrf` tras cada cambio de identidad.
