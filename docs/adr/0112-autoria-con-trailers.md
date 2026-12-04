# ADR-0112 — La autoría va en el autor del commit y en *trailers* `S-Brain-*`, que son la fuente de verdad; un commit sin *trailers* es del propietario

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#17 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SYNC-037 a SYNC-045 |

## Contexto
Cada commit del sistema tiene que registrar quién originó el cambio (ALC-027), el token del agente (SEC-043) y, si viene de una propuesta, que la aprobó el propietario (PERM-023). El estado de revisión de una página se calcula de git (FM-021, ADR-0020), y marcar una página como revisada tiene que quedar en el historial aunque no cambie el contenido. Las secciones de las operaciones ya fijan mensajes con *trailers* `S-Brain-Operation`, `S-Brain-Vault`, `S-Brain-Source` y `S-Brain-Page` (ING-035, ING-036, QRY-024, IDX-010), y dejan para Gitea \#17 (histórico) los de autoría y los mensajes de las demás operaciones. El *push* lo hace la cuenta de servicio (SEC-025). Los commits de la edición externa (ALC-012) no pasan por el sistema.

## Opciones consideradas
1. **Autor por actor y *trailers***: el autor git es el propietario o el agente y el *committer* es el sistema. Los *trailers* `S-Brain-*` llevan el actor, el token, la propuesta y la resolución, y son lo que interpreta el sistema.
2. **Solo autor git**: el actor se deduce del nombre y del correo del autor.
3. **Solo *trailers***: el autor y el *committer* son siempre el sistema.

## Criterios de evaluación

| Criterio | 1. Autor y *trailers* | 2. Solo autor | 3. Solo *trailers* |
|---|---|---|---|
| Legible en Gitea y en `git log` | Sí | Sí | No: todo aparece como del sistema |
| Registra la aprobación, el token y el conflicto | Sí | No | Sí |
| El sistema lo interpreta sin ambigüedad | Sí | Frágil: depende de los nombres | Sí |

## Decisión
Se adopta la **opción 1**. Son la fuente de verdad los *trailers* `S-Brain-Actor` (`owner`, `agent` o `system`) y, para los agentes, `S-Brain-Token`. El autor git es el propietario (con nombre y correo configurables) o el agente (con el nombre del token), y el *committer* es siempre el sistema. Un commit sin `S-Brain-Actor` se atribuye al propietario, como edición externa. Marcar una página como revisada es un commit vacío con el *trailer* `S-Brain-Reviewed`. Todos los mensajes siguen la forma `<tipo>(<vault>): <resumen>`, con un catálogo cerrado de operaciones.

## Consecuencias
- **Positivas:** el historial se lee bien en Gitea, y el sistema calcula la autoría y la revisión sin ambigüedad. Las operaciones aprobadas y las resoluciones quedan trazadas.
- **Negativas / costes asumidos:** cada revisión deja un commit vacío en el historial. Un commit externo podría falsificar los *trailers*. Se acepta porque el único humano con acceso a los repositorios es el propietario (ADR-0006).
- **Impacto en otras secciones o issues:** ALC-027, FM-021, UI-021, UI-042, PERM-023, SEC-043, IDX-010, IDX-017, ING-035, ING-036, QRY-024, DEP-026 (claves `git.owner_name` y `git.owner_email`).
