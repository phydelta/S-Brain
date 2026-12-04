# ADR-0078 — Sin clasificación de confidencialidad entre vaults en v1

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-040 |

## Contexto
La issue Gitea \#18 (histórico) plantea la fuga entre vaults: que contenido de un vault privado acabe en uno compartido, al archivar una query de varios vaults (QRY-004, QRY-015) o al citar entre vaults (ADR-0025). En v1 no hay vaults compartidos desde el sistema: todos los repositorios están en el Gitea del propietario (ADR-0007), todos los canales ven todos los vaults (ADR-0016) y no hay restricciones de lectura por vault (PERM-003). Aun así, el propietario puede compartir un repositorio con otras personas en Gitea, fuera del sistema, y el sistema no lo sabe.

## Opciones consideradas
1. **Sin clasificación en v1**: todos los vaults tienen el mismo nivel de confianza. Las reglas comunes piden al agente avisar cuando lleva contenido de un repositorio a otro.
2. **Clasificación por vault** (`private`, `shared`) en `vault.yaml`, con reglas que impiden citar o archivar contenido de un vault `private` en uno `shared`.

## Criterios de evaluación

| Criterio | 1. Sin clasificación | 2. Clasificación |
|---|---|---|
| Casos de v1 que lo necesitan | Ninguno: no hay vaults compartidos desde el sistema | Repos compartidos en Gitea fuera del sistema |
| Eficacia real | Depende del aviso y del propietario | Parcial: impide referencias, no que el agente copie texto parafraseado |
| Coste | Bajo | Medio: esquema, validación, reglas y pruebas |
| Coherencia con ADR-0016 | Total | Reintroduce `visibility`, descartado en ADR-0016 |

## Decisión
Se adopta la **opción 1**. En v1 **no hay clasificación de confidencialidad** entre vaults. Las reglas comunes indican al agente que, cuando lleve a un vault contenido obtenido de un vault de **otro repositorio**, lo diga al propietario y nombre los vaults de origen, más allá de las referencias con prefijo (LNK-010).

## Consecuencias
- **Positivas:** ninguna configuración nueva. La regla cubre el caso real: repositorios con distinta audiencia en Gitea.
- **Negativas / costes asumidos:** si el propietario comparte un repositorio en Gitea, evitar fugas hacia él depende de los avisos y de su revisión.
- **Impacto en otras secciones o issues:** SCH-004 (tema nuevo de las reglas comunes). Si se reabre ADR-0007 (repositorios compartidos o agente invitado), habrá que revisar esta decisión junto con ADR-0016.
