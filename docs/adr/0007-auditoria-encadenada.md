# ADR 0007 · Auditoría encadenada e inmutable

- Estado: aceptada
- Decisión: `audit_events` con hash SHA-256 encadenado (escritura serializada con bloqueo consultivo), detalles saneados (se eliminan claves con nombres de secretos) y disparador que rechaza `UPDATE` y `DELETE` salvo depuración explícita por retención (`SET LOCAL portal.audit_purge = 'on'`). Exportación CSV con neutralización de fórmulas, solo con `portal.audit.export`.
- Consecuencias: alteraciones detectables con `GET /api/v1/platform/audit/verify`; la depuración por retención rompe la cadena en el punto de corte y debe registrarse como evento.
