# ADR 0005 · RBAC por tenant con alcance y denegación por defecto

- Estado: aceptada
- Decisión: permisos de catálogo (código estable) agrupados en roles por tenant; asignaciones a miembro o grupo con alcance Tenant/Environment/Application/Project/Resource. Llaves foráneas compuestas `(tenant_id, id)` impiden asignar roles o grupos de otro tenant. Plantillas: tenant-admin (sin permisos de negocio), designer, publisher, operator, business-user, auditor. Reglas: nadie cambia sus propios privilegios; solo quien tiene un permiso administrativo puede otorgarlo; no se puede dejar el tenant sin administrador.
- Consecuencias: el cliente oculta opciones, pero toda decisión ocurre en `AccessService`; las denegaciones se auditan.
