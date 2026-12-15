# ADR 0008 · Integraciones por contrato; Workflow con simulador solo fuera de producción

- Estado: aceptada
- Decisión: los productos publican recursos con `POST /api/v1/publications` (idempotente por tenant+ambiente+producto+recurso+versión); el producto del llamador sale del cliente OIDC, no del cuerpo. Los destinos son URLs HTTPS registradas por plataforma; el portal construye la URL final y valida rutas relativas. Studio Workflow no existe: se define `IWorkflowTasksAdapter` (contrato HTTP en `docs/integraciones.md`) con un simulador que el arranque rechaza en producción. Un fallo de Workflow devuelve estado "no disponible" sin afectar el resto. Antes de aprobar, el portal vuelve a consultar la tarea y exige mismo responsable y revisión.
- Consecuencias: SAML 2.0 y Negotiate/Kerberos quedan como adaptadores separados por construir (ver `docs/sso.md`).
