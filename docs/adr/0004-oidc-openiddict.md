# ADR 0004 · Proveedor OIDC con OpenIddict (Authorization Code + PKCE, RS256)

- Estado: aceptada
- Decisión: OpenIddict 7 sobre EF Core. Aplicaciones: Authorization Code + PKCE S256 obligatorio, clientes confidenciales, redirecciones exactas. Productos: `client_credentials` vinculado a un producto en `service_clients`. Tokens JWT RS256 sin cifrar (las APIs validan con JWKS), una audiencia por producto (`studio-forms-api`, `studio-bi-api`…), vigencia de 5 minutos; el canje y la renovación revalidan sesión, usuario, tenant activo y permisos. Llaves fuera del repositorio; en desarrollo se generan en `.portal-data/keys`.
- Alternativas: Duende IdentityServer (licencia comercial), Keycloak (otro runtime que operar). Se descartan por costo operativo.
- Consecuencias: un token de Forms no sirve en BI; retirar un permiso surte efecto como máximo en la vigencia del token de acceso, y de inmediato en operaciones críticas que usan introspección.
