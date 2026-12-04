# ADR-0110 — Un conflicto es un mismo fichero cambiado por los dos lados; agrupa la operación entera y no se combina solo dentro de un fichero

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#17 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SYNC-005 a SYNC-007, SYNC-024 a SYNC-036 |

## Contexto
ADR-0011 fija que el propietario resuelve los conflictos desde la web. Deja para Gitea \#17 (histórico) qué cuenta como «misma página» y «concurrente», y si los cambios sin solape se combinan solos. Las operaciones del sistema son atómicas: un ingest o un renombrado tocan varios ficheros en un solo commit (ING-029, VAULT-018). `index.md` lo genera el sistema (ADR-0049) y `log.md` solo crece por el final (ADR-0053). Un conflicto puede aparecer en tres puntos: una escritura de un agente sobre una versión superada (ING-032, MCP-021), la aprobación de una propuesta desfasada (PERM-022) y la reaplicación de commits sin publicar (ADR-0109). En la web, el editor ya resuelve el choque antes de guardar (UI-040).

## Opciones consideradas
Granularidad:
1. **Fichero**: hay conflicto si un mismo fichero cambió en los dos lados desde la base común.
2. **Líneas**: combinación automática del texto a tres bandas (como `git merge`); solo hay conflicto si los cambios se solapan.
3. **Vault**: cualquier cambio en el vault desde la base es conflicto.

Unidad del conflicto:
- **a.** La operación entera (todos sus ficheros), para conservar su atomicidad.
- **b.** Cada fichero por separado.

## Criterios de evaluación

| Criterio | 1. Fichero | 2. Líneas | 3. Vault |
|---|---|---|---|
| Conflictos falsos | Pocos: en un sistema mono-usuario es raro que el mismo fichero cambie a la vez en los dos lados | Mínimos | Muchos |
| Riesgo de una combinación incorrecta que nadie revisa (frontmatter, tablas, Mermaid) | Ninguno | Real: dos cambios sin solape pueden dejar una página incoherente | Ninguno |
| Ficheros binarios de `raw/` | Igual que el resto | No aplicable | Igual |
| Complejidad | Baja | Media | Baja |

| Criterio | a. Operación | b. Fichero |
|---|---|---|
| Atomicidad (ING-029) | Se conserva | Se rompe: un ingest queda a medias |
| Trabajo del propietario | Ve la operación completa | Ve piezas sueltas |

## Decisión
Se adoptan la **opción 1** y la **a**. Dos cambios son concurrentes si parten de una base común y ninguno conoce al otro, y chocan si cambian el mismo fichero (la misma ruta). Si hay choque, la operación entrante entera se convierte en un conflicto, que se guarda en la base del estado. El propietario lo resuelve fichero a fichero (versión entrante, actual o combinada) y la resolución se confirma en un único commit. Dentro de un fichero no hay combinación automática, salvo `index.md`, que se regenera (IDX-011), y `log.md`, cuyas entradas añadidas por los dos lados se juntan.

## Consecuencias
- **Positivas:** nada se combina sin que el propietario lo vea. Las operaciones siguen siendo atómicas también al resolver. Los binarios se tratan igual que el texto.
- **Negativas / costes asumidos:** dos cambios en partes distintas de la misma página generan un conflicto que una combinación por líneas habría evitado. Se acepta porque en un sistema mono-usuario será poco frecuente.
- **Impacto en otras secciones o issues:** ALC-041 a ALC-043, CU-11, ING-032, MCP-021, PERM-022, UI-053, IDX-011. Más adelante podría añadirse una combinación por líneas como sugerencia en la vista de resolución, sin cambiar esta decisión.
