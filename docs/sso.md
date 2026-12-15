# Inicio de sesión único (SSO) y federación

## Componentes

- **Portal**: proveedor OIDC (OpenIddict). Descubrimiento en `/.well-known/openid-configuration`, llaves en `/.well-known/jwks`.
- **Aplicaciones de producto** (Forms, BI, BRM, IA, Workflow): clientes confidenciales con Authorization Code + PKCE (BFF) y APIs que validan JWT RS256 con audiencia propia.
- **IdP externos del tenant**: OIDC genérico, Entra ID, AD FS (OIDC), Google y cuenta Microsoft.

## Secuencia: una sesión abre dos aplicaciones

```mermaid
sequenceDiagram
  actor U as Usuario
  participant B as Navegador
  participant P as Studio Portal
  participant F as App Forms (BFF)
  participant BI as App BI (BFF)
  U->>B: Abre Forms
  B->>F: GET /forms/…
  F-->>B: 302 /connect/authorize (client_id=forms, PKCE S256, state, nonce)
  B->>P: GET /connect/authorize (cookie __Host-portal-session)
  alt sin sesión
    P-->>B: 302 /login?returnUrl=/connect/authorize…
    U->>P: contraseña + TOTP (o IdP externo)
    P-->>B: Set-Cookie sesión; vuelve a /connect/authorize
  end
  P->>P: sesión completa, tenant activo, permisos del producto
  P-->>B: 302 https://forms…/signin-oidc?code&state&iss
  B->>F: code
  F->>P: POST /connect/token (secreto + code_verifier)
  P->>P: revalida sesión, usuario, tenant y permisos
  P-->>F: access_token (aud=studio-forms-api, tid, perm) + id_token + refresh_token
  U->>B: Abre BI
  B->>BI: GET /bi/…
  BI-->>B: 302 /connect/authorize (client_id=bi)
  B->>P: GET /connect/authorize (misma cookie, sin credenciales)
  P-->>B: 302 https://bi…/signin-oidc?code
  BI->>P: POST /connect/token
  P-->>BI: access_token (aud=studio-bi-api)
```

## Reglas

| Regla | Implementación |
|---|---|
| Tenant | El tenant activo es el de la sesión del portal; viaja en `tid`. Al cambiar de tenant, los refresh tokens emitidos para el anterior dejan de canjearse. |
| Permisos | `perm` contiene solo los permisos del producto del cliente. Sin permisos del producto, `/connect/authorize` responde `access_denied`. |
| Vigencia | Acceso 5 min; código 2 min; refresh 8 h. Cada canje revalida la sesión. Operaciones críticas: introspección (`/connect/introspect`). |
| Cierre de sesión | `/connect/endsession` cierra la sesión del portal; cierre global revoca todas las sesiones y los tokens de aplicaciones. |
| Suspensión | Suspender un tenant quita el contexto de las sesiones, revoca tokens de aplicaciones y rechaza nuevos canjes. |
| Productos no verificados | Un producto queda "Pendiente" hasta comprobar que valida tokens del portal; sus publicaciones no se muestran. |

## Federación con IdP externos

1. El administrador del tenant registra el proveedor (autoridad, cliente, secreto cifrado con Data Protection, alcance, aprovisionamiento, mapeo de grupos por identificador externo).
2. Debe **probarlo** (descubrimiento y llaves) antes de activarlo. Exigir el proveedor (deshabilitar cuenta local para los dominios verificados) requiere un administrador de plataforma con MFA.
3. Flujo: `GET /api/v1/auth/external/{tenant}/{proveedor}` → IdP con `state`, `nonce` y PKCE (guardados con hash, 10 minutos, un uso) → `GET /api/v1/auth/external/callback`.
4. La cuenta se resuelve por **emisor + sujeto**. Sin vínculo previo solo se entra por invitación, por vínculo explícito desde el perfil (con reautenticación) o por aprovisionamiento de dominio verificado cuando no existe una cuenta con ese correo. Una cuenta social con el mismo correo **no hereda** la cuenta local.
5. Si el IdP no acredita MFA (`amr`) y el usuario lo requiere, la sesión queda restringida hasta verificar el TOTP del portal. Se puede exigir un `acr` mínimo por proveedor.
6. Cambios de configuración guardan la versión anterior y se pueden revertir.

Pendiente: SAML 2.0 (biblioteca dedicada, p. ej. Sustainsys.Saml2) y Negotiate/Kerberos para intranet; ambos como adaptadores que terminan en `AuthService.CompleteLoginAsync`.

## Conectar una aplicación (resumen)

Ver [integraciones.md](integraciones.md#conectar-una-microaplicación). La aplicación de referencia `samples/Studio.Portal.SampleApp` implementa ambos lados (BFF y API).
