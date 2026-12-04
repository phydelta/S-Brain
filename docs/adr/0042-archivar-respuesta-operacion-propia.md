# ADR-0042 — Archivar una respuesta es una operación propia y atómica

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#12 (histórico) |
| Sustituye a | — |
| Requisitos derivados | QRY-010 a QRY-013, QRY-019 |

## Contexto
En el borrador (§7, §10), archivar una respuesta era escribir una página con `write_page` o `propose_change`. La issue Gitea \#12 (histórico) pregunta qué tipo y qué frontmatter tiene la página archivada, cómo se registra en `log.md` y qué pasa si ya existe una síntesis equivalente.

FM-016 ya fija que una respuesta archivada es una página `synthesis` que referencia en `based_on` las páginas y en `sources` las fuentes que se usaron. El ingest es una operación propia con un conjunto de cambios atómico (ADR-0037), y su entrada de `log.md` la genera el sistema (ADR-0038). Para generar una entrada de log de una query, el sistema necesita saber que una escritura es un archivado y cuál fue la pregunta.

## Opciones consideradas
1. **Operación propia**: «archivar una respuesta» lleva la pregunta y un conjunto de cambios: crear o actualizar una página `synthesis` y, si hace falta, añadir enlaces a ella en otras páginas y en `index.md`. Se valida y se confirma entero, como un ingest.
2. **Escritura normal**: el agente escribe la página `synthesis` con la operación genérica de escritura. El sistema no distingue un archivado de cualquier otra página.

## Criterios de evaluación

| Criterio | 1. Operación propia | 2. Escritura normal |
|---|---|---|
| Entrada de `log.md` y commit generados por el sistema | Sí, con la pregunta | No: el sistema no sabe que es un archivado |
| Comprobar FM-016 de forma específica | Sí | Solo las reglas generales |
| Página nueva enlazada desde otras en el mismo commit | Sí | Varias escrituras sueltas |
| Superficie de la interfaz MCP | Una operación más | Ninguna nueva |

## Decisión
- El sistema ofrece una operación propia, **archivar una respuesta**, con la pregunta, la versión base y un conjunto de cambios.
- El conjunto crea o modifica **exactamente una** página `synthesis` (la *página de respuesta*). Puede además modificar otras páginas del mismo vault y su `index.md`, por ejemplo para enlazar la respuesta. No admite otros cambios.
- Se aplican las reglas del conjunto de cambios del ingest: validación completa, todo o nada, un único commit o una única propuesta, y conflicto si algo cambió desde la versión base.
- Si ya existe una síntesis que responde a lo mismo, se actualiza esa página en lugar de crear otra. Lo decide el propietario con el agente; el sistema no detecta síntesis equivalentes.

## Consecuencias
- **Positivas:** cada archivado queda registrado con su pregunta y se puede revisar como una unidad. La respuesta no nace huérfana si el agente la enlaza en el mismo conjunto.
- **Negativas / costes asumidos:** el servidor MCP tiene una operación más. Una página `synthesis` escrita con la operación genérica no cuenta como respuesta archivada ni deja entrada `query` en el log.
- **Impacto en otras secciones o issues:** §6.3 (FM-016), §8.2 (Gitea \#15 (histórico): la operación), §9 (Gitea \#16 (histórico)).
