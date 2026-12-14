# ADR 0001 · Studio Portal como producto independiente

- Estado: aceptada (2026-12-14)
- Contexto: SAC Web IA comparte base de datos con otro sistema y mezcla dominio de soporte con seguridad. Los productos Studio no tienen una identidad común.
- Decisión: solución .NET 10 propia (`Studio.Portal.*`) con base y esquema `portal`, migraciones propias y sin dependencias de SAC. SAC solo es referencia (ver `docs/reutilizacion-sac.md`).
- Consecuencias: despliegue y ciclo de vida independientes; los productos se integran por contratos (OIDC y API de publicaciones), nunca por base compartida.
