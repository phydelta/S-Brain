# ADR-0113 — Con el remoto caído, el servicio sigue aceptando escrituras y las publica cuando vuelve

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#17 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SYNC-017, SYNC-018, SYNC-023 |

## Contexto
NFR-023 obliga a seguir sirviendo las lecturas de un repositorio cuyo remoto no responde, y deja a Gitea \#17 (histórico) qué pasa con las escrituras. CU-12 (1b) adelanta que el sistema sigue funcionando con el contenido local y muestra los cambios sin publicar. Los commits que el servicio no ha publicado solo existen en el volumen de datos, cuyo contenido no tiene copia de seguridad (ADR-0099): el RPO de NFR-034 ya asume que se pierden si se pierde el volumen.

## Opciones consideradas
1. **Escrituras locales**: el servicio confirma en el clon y publica cuando vuelve el remoto, con reintentos.
2. **Solo lectura**: mientras el remoto no responde, el servicio rechaza las escrituras de ese repositorio.

## Criterios de evaluación

| Criterio | 1. Escrituras locales | 2. Solo lectura |
|---|---|---|
| El propietario y el agente siguen trabajando | Sí | No |
| Riesgo de divergencia con el remoto | Sí, resuelto por ADR-0109 y ADR-0110 | No |
| Riesgo de pérdida si se pierde el volumen | Los commits sin publicar (ya asumido en NFR-034) | Ninguno adicional |

## Decisión
Se adopta la **opción 1**. Con el remoto caído, el servicio sigue confirmando escrituras en el clon, reintenta la sincronización con esperas crecientes hasta `sync.retry_max_seconds` y muestra en la web los commits sin publicar y su antigüedad. Cuando el remoto vuelve, integra sus cambios (ADR-0109) y publica.

## Consecuencias
- **Positivas:** un corte de Gitea no interrumpe el trabajo.
- **Negativas / costes asumidos:** cuanto más dura el corte, más probable es un conflicto con cambios externos y más se perdería si se perdiera el volumen de datos. La web lo avisa.
- **Impacto en otras secciones o issues:** NFR-023, NFR-034, CU-12, UI-055, REPO-013.
