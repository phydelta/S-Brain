# ADR-0027 — Una fuente se puede retirar con aviso, pero no sustituir

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#8 (histórico) |
| Sustituye a | — |
| Requisitos derivados | BIN-014, BIN-015, BIN-016 |

## Contexto
ALC-023 prohíbe modificar el contenido de una fuente registrada, y dejó para Gitea \#8 (histórico) y Gitea \#11 (histórico) si se puede retirar o sustituir. Retirar una fuente puede ser necesario, por ejemplo si se registró por error o contiene datos que no deben estar en el vault. Las cite-keys son el nombre de la fuente y no cambian (ADR-0024, LNK-011).

Con LFS (ADR-0026), borrar un fichero de `raw/` no borra su objeto del servidor: el historial lo sigue referenciando. Para eliminarlo de verdad hay que reescribir el historial y limpiar el almacenamiento LFS de Gitea.

## Opciones consideradas
1. **Retirar con aviso; no sustituir**: como al borrar una página (ADR-0019), el sistema muestra qué la cita y pide confirmación, y las citas quedan rotas. Una versión nueva de una fuente es otra fuente con otro nombre.
2. **Retirar solo si nadie la cita**: primero hay que quitar las citas.
3. **Ni retirar ni sustituir en v1**: solo por edición externa.

## Criterios de evaluación

| Criterio | 1. Retirar con aviso | 2. Solo sin citas | 3. Nada en v1 |
|---|---|---|---|
| Coherencia con el borrado de páginas (ADR-0019) | Total | Baja | Baja |
| Esfuerzo para retirar una fuente citada | Bajo | Alto | Hay que salir del sistema |
| Integridad de las citas | Se rompen, de forma visible (LNK-017) | Se conserva | Se rompen si se hace fuera |

## Decisión
- El sistema **permite retirar** una fuente (o una imagen de `raw/assets/`). Antes, muestra las páginas que la citan o la incrustan y pide **confirmación explícita**. Las citas que queden pasan a ser referencias rotas.
- **No existe sustituir**: una fuente no cambia de contenido. Una versión nueva se registra como otra fuente, con otro nombre.
- Retirar una fuente **no purga** su objeto del historial ni del almacenamiento LFS. Purgarlo es un procedimiento manual de operación (Gitea \#22 (histórico)), no una función del sistema en v1.

## Consecuencias
- **Positivas:** se pueden corregir registros erróneos sin salir del sistema. Una cita nunca apunta en silencio a un contenido distinto del que se citó.
- **Negativas / costes asumidos:**
  - Retirar una fuente no elimina sus datos del servidor. Si contiene datos sensibles, hace falta el procedimiento de purga.
  - Una versión nueva de un documento obliga a actualizar a mano las citas que deban apuntar a ella.
- **Impacto en otras secciones o issues:** Gitea \#11 (histórico) (el ingest de una versión nueva de un documento), Gitea \#15 (histórico) y Gitea \#16 (histórico) (si un agente puede retirar una fuente o solo proponerlo), Gitea \#20 (histórico) (pantalla de retirar), Gitea \#22 (histórico) (procedimiento de purga).
