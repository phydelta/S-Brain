# ADR-0093 — El markdown se interpreta como CommonMark con tablas, tachado, listas de tareas, autoenlaces y notas al pie

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-015 |

## Contexto
La especificación fija la sintaxis propia del sistema (wikilinks, embeds y citas, §6.4; bloques Mermaid, §6.6) y usa CommonMark para los bloques de código (DIAG-002), pero no dice qué variante de markdown se renderiza. El contenido se edita también fuera del sistema (ALC-012), con compatibilidad parcial con Obsidian (LNK-019), y Obsidian admite tablas, tachado, listas de tareas, notas al pie, resaltado y *callouts*.

## Opciones consideradas
1. **CommonMark con extensiones de GitHub** (tablas, tachado, listas de tareas, autoenlaces) **y notas al pie**.
2. **Solo CommonMark**.
3. **Todo lo de Obsidian**, también resaltado (`==texto==`) y *callouts* (`> [!nota]`).

## Criterios de evaluación

| Criterio | 1. CommonMark + GFM + notas | 2. CommonMark | 3. Obsidian |
|---|---|---|---|
| Tablas (habituales en notas técnicas) | Sí | No | Sí |
| Se ve bien en Gitea y en otros editores | Sí | Sí | En parte |
| Especificación pública y estable | Sí | Sí | No |

## Decisión
Se adopta la **opción 1**. La web renderiza **CommonMark** con **tablas, tachado, listas de tareas, autoenlaces y notas al pie**, más la sintaxis propia de §6.4 y los bloques Mermaid. Las listas de tareas se muestran sin poder marcarse desde la vista. El resaltado y los *callouts* de Obsidian se muestran como texto normal y quedan fuera de v1.

## Consecuencias
- **Positivas:** el contenido se ve igual en la web, en Gitea y en la mayoría de editores.
- **Negativas / costes asumidos:** parte de la sintaxis de Obsidian no se renderiza.
- **Impacto en otras secciones o issues:** LNK-019 (compatibilidad parcial), SEC-036 (el HTML incrustado se sanea).
