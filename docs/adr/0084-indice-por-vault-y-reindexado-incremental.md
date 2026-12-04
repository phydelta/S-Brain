# ADR-0084 — Un índice por vault en `.kb/search.db`, actualizado por diferencias de git antes de responder, y reconstruido de forma atómica

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#19 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SRCH-016 a SRCH-023 |

## Contexto
Los derivados de cada vault van en su `.kb/`, dentro del clon del servicio (ARQ-008), y se reconstruyen si se borran. El índice se actualiza solo tras cada cambio, también los que llegan del remoto (ALC-036). El borrador (§11.2) propone reindexar por `git diff` desde el último commit indexado. Con el servicio central hay un solo índice por vault (comentario de Gitea \#19 (histórico)). Una escritura del agente suele ir seguida de una búsqueda que debe encontrarla.

## Opciones consideradas
Cómo se detecta qué reindexar:
1. **Diferencias de git** entre el commit indexado y el actual, con reconstrucción completa en los casos que no cubre.
2. **Hash de cada fichero**: recorrer el vault y comparar.
3. **Reconstrucción completa** en cada cambio.

Cuándo:
- **a.** Antes de que la operación responda (lectura de lo propio).
- **b.** En segundo plano, con retraso.

## Criterios de evaluación

| Criterio | 1. git diff | 2. Hash | 3. Completa |
|---|---|---|---|
| Coste por cambio | Proporcional al cambio | Proporcional al vault | Proporcional al vault |
| Renombrados, borrados | Sí (`--name-status`) | Sí | Sí |
| *Force-push* o historia reescrita | Reconstrucción completa | Sin problema | Sin problema |

| Criterio | a. Antes de responder | b. En segundo plano |
|---|---|---|
| El agente encuentra lo que acaba de escribir | Siempre | No siempre |
| Latencia de la escritura | Unos milisegundos más por página (léxico) | Ninguna |

## Decisión
Se adoptan la **opción 1** y la **a**. Cada vault tiene su índice en **`.kb/search.db`**, con el formato del índice, la versión del analizador y el **commit indexado**. Tras cada commit del sistema, el índice léxico se actualiza con las diferencias de git **antes de que la operación responda**. Los cambios que llegan del remoto se indexan antes de servir la nueva versión del vault. El índice se **reconstruye entero** si falta, no se puede leer, cambia su formato o el analizador, o el commit indexado no es antecesor del actual. La reconstrucción se hace en un fichero nuevo que sustituye al anterior de una vez; mientras tanto se sigue usando el anterior.

## Consecuencias
- **Positivas:** el agente siempre encuentra lo que acaba de escribir. El coste de actualizar no crece con el vault.
- **Negativas / costes asumidos:** la primera construcción de un vault deja su búsqueda no disponible unos segundos (error `index-unavailable`). En la Fase 2, los vectores pueden ir por detrás del índice léxico (SRCH-033).
- **Impacto en otras secciones o issues:** §11 (Gitea \#17 (histórico): momento en que se sirve una versión nueva incorporada del remoto), MCP-016 y API-006 (nuevo código `index-unavailable`), §8.3 (Gitea \#20 (histórico): reconstruir a petición).
