# ADR-0061 — Las funciones reservadas al propietario no se ofrecen por MCP

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | MCP-037; cambian las notas de ALC-017 y CU-13 |

## Contexto
La issue Gitea \#15 (histórico) enumera herramientas candidatas como `list_proposals` / `approve_proposal` y `sync`, y CU-13 (crear un vault) dejaba abierto si se hace desde la web o por MCP. ADR-0009 reserva al propietario la aprobación de las propuestas; LINT-028 le reserva descartar hallazgos; FM-021, marcar páginas como revisadas; ADR-0034, cambiar las reglas del vault. La sincronización es automática (ADR-0010).

## Opciones consideradas
1. **Solo en la web**: el MCP no ofrece aprobar o rechazar propuestas, crear vaults, descartar hallazgos, marcar revisiones, regenerar el índice ni sincronizar. Sí ofrece consultar las propuestas.
2. **También por MCP**: herramientas para todo, con la política de §9 decidiendo quién puede usarlas.

## Criterios de evaluación

| Criterio | 1. Solo en la web | 2. También por MCP |
|---|---|---|
| Un agente puede aprobar sus propios cambios | No | Depende de la política y de la identificación del cliente |
| Revisión humana real (ADR-0009) | Garantizada por el canal | Depende de las reglas |
| Comodidad del propietario en Claude Code | Menor | Mayor |
| Superficie del contrato | Menor | Mayor |

## Decisión
El servidor MCP **no ofrece** las funciones reservadas al propietario: aprobar o rechazar propuestas, crear vaults, descartar hallazgos semánticos, marcar páginas como revisadas, regenerar `index.md`, lanzar la sincronización, aceptar excepciones de lint ni cambiar la configuración. Las hace el propietario desde la web. El MCP **sí** ofrece consultar las propuestas, para que el agente sepa qué cambios suyos siguen pendientes.

## Consecuencias
- **Positivas:** el canal MCP no puede saltarse la revisión humana, aunque el agente se equivoque o lo engañe un contenido.
- **Negativas / costes asumidos:** el propietario tiene que ir a la web para aprobar o para crear un vault.
- **Impacto en otras secciones o issues:** §1.2 (ALC-017), §4.3 (CU-13: solo web), §8.3 (Gitea \#20 (histórico)), §9 (Gitea \#16 (histórico)).
