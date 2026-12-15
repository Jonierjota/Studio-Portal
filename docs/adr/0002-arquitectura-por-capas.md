# ADR 0002 · Capas Domain / Application / Infrastructure / Api

- Estado: aceptada
- Decisión: dominio sin dependencias; servicios de aplicación con puertos (`IPortalDb`, `IAuditLog`, `IEmailSender`, `ISecretProtector`, `IExternalOidcClient`, `IWorkflowTasksAdapter`); EF Core/OpenIddict/adaptadores en Infrastructure; API mínima en Api. Una prueba de arquitectura verifica que el dominio no referencia otras capas.
- Consecuencias: las reglas de seguridad (anti-escalamiento, último administrador, aislamiento) se prueban sin HTTP y se reutilizan desde la API y los comandos.
