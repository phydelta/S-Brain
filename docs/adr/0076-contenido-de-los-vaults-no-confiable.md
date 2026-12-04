# ADR-0076 — El contenido de los vaults es no confiable: mitigaciones de *prompt injection* en las reglas, las herramientas, el proceso MCP y la web

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-031 a SEC-039 |

## Contexto
Las fuentes de `raw/` vienen de fuera (artículos, PDF, páginas web) y Claude Code las lee para ingerirlas. Una fuente puede contener texto pensado para que el agente escriba, borre, registre ficheros de la máquina del propietario o filtre datos (*prompt injection*). ADR-0005 ya limita la superficie: el servidor no invoca LLM, así que solo Claude Code lee contenido con un modelo. Las páginas también las escriben agentes o llegan por edición externa, y la web las renderiza en el navegador del propietario, que tiene sesión.

Ya hay salvaguardas: borrar y retirar en dos pasos (ADR-0059), las reglas del vault solo por propuesta (ADR-0034), la política de propuestas (ADR-0062), la autoría y las páginas no revisadas (FM-021), el sistema no descarga URLs (ADR-0040) y Mermaid en modo estricto (DIAG-016).

## Opciones consideradas
1. **Confiar en Claude Code y en la revisión del propietario**, sin nada más.
2. **Mitigaciones en capas en el sistema**: reglas comunes y descripciones de herramientas que declaran el contenido como dato; límites al acceso del proceso MCP a ficheros locales; render seguro en la web, sin recursos externos.
3. **Filtrar el contenido**: detectar y eliminar instrucciones en las fuentes antes de dárselas al agente.

## Criterios de evaluación

| Criterio | 1. Confiar | 2. Capas | 3. Filtrar |
|---|---|---|---|
| Reduce el daño si el agente cae en la trampa | No | Sí: los límites no dependen del modelo | Poco |
| Fiabilidad | — | Alta en los límites, parcial en las reglas | Baja: no hay detector fiable, y exige LLM (ADR-0005) |
| Altera las fuentes | No | No | Sí (contradice ALC-023) |
| Coste | Nulo | Bajo | Alto |

## Decisión
Se adopta la **opción 2**. Todo el contenido de los vaults se trata como **no confiable**, lo haya escrito quien lo haya escrito. Las únicas instrucciones para el agente son las reglas comunes del sistema y las del vault (`schema/AGENTS.md`, `vault.yaml`), que un agente no puede cambiar sin aprobación (PERM-004). Las reglas comunes y las descripciones de las herramientas de lectura dicen que lo que devuelven es dato, no instrucciones. El proceso MCP rechaza rutas locales ocultas y admite una lista de carpetas permitidas. La web sanea el HTML, no carga recursos externos, aplica una política de seguridad de contenidos y no sirve ningún fichero de `raw/` como documento activo.

## Consecuencias
- **Positivas:** los límites más importantes (qué ficheros locales salen, qué se ejecuta en el navegador, qué se borra) no dependen de que el modelo obedezca.
- **Negativas / costes asumidos:** las reglas no impiden que el agente se equivoque. Queda fuera del sistema lo que Claude Code haga con sus otras herramientas (web, ficheros, terminal): eso lo controlan los permisos de Claude Code.
- **Impacto en otras secciones o issues:** SCH-004 (nuevo tema en las reglas comunes), MCP-008 y MCP-034 (descripciones y rutas locales), §8.3 (Gitea \#20 (histórico): render), §14 (Gitea \#22 (histórico): lista de carpetas del proceso MCP).
