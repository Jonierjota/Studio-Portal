# ADR 0006 · Política de seguridad versionada en dos niveles

- Estado: aceptada
- Decisión: política base de plataforma dentro de límites de producto (`SecurityPolicySettings.Limits`) y política opcional por tenant que solo puede reforzarla. Cada cambio crea una versión con motivo y autor, requiere reautenticación reciente y se audita; se puede restaurar una versión anterior.
- Consecuencias: el usuario con varios tenants recibe la política más estricta entre los suyos para contraseña y bloqueo.
