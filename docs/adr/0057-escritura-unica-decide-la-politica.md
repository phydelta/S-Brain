# ADR-0057 — Una sola herramienta por operación de escritura; la política decide si se confirma o se propone

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | MCP-021, MCP-022 |

## Contexto
El borrador (§10) separa `write_page` (escritura directa) y `propose_change` (propuesta). ADR-0009 introduce las propuestas en v1 y §9 (Gitea \#16 (histórico)) define cuándo un cambio de un agente se escribe directamente y cuándo queda como propuesta. ING-031 y QRY-021 ya establecen que es el sistema quien guarda el conjunto como propuesta si la política lo exige.

## Opciones consideradas
1. **Una sola herramienta por operación**: cada operación de escritura aplica la política y responde si quedó confirmada o como propuesta. Un parámetro opcional `propose` fuerza la propuesta.
2. **Herramientas separadas**: `write_*` falla si la política exige propuesta, y el agente repite la llamada con `propose_*`.

## Criterios de evaluación

| Criterio | 1. Una sola | 2. Separadas |
|---|---|---|
| Número de herramientas | Una por operación | Dos por operación |
| Coherencia con ING-031 y QRY-021 | Total | Hay que repetir el conjunto |
| La política vive en un solo sitio | Sí, en el sistema | El agente tiene que conocerla o probar |
| El agente puede pedir revisión aunque pudiera escribir | Con `propose` | Con `propose_*` |

## Decisión
Cada operación de escritura tiene **una sola herramienta**. El sistema valida la petición, aplica la política de §9 y responde con el resultado: **confirmado** (con su commit) o **propuesto** (con el identificador de la propuesta). Que la política exija propuesta **no es un error**. El parámetro opcional `propose: true` hace que el cambio quede como propuesta aunque la política permita escribirlo directamente. No existe una herramienta `propose_change` genérica.

## Consecuencias
- **Positivas:** menos herramientas y un único punto donde se aplica la política. El agente no tiene que reintentar.
- **Negativas / costes asumidos:** el agente solo sabe el resultado al recibir la respuesta. Las reglas comunes deben explicarle que un cambio propuesto no está aún en el vault.
- **Impacto en otras secciones o issues:** §9 (Gitea \#16 (histórico): la política no necesita una herramienta propia), §8.3 (Gitea \#20 (histórico): revisión de propuestas).
