# ADR-0049 — `index.md` lo genera el sistema y se versiona

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#14 (histórico) |
| Sustituye a | — |
| Requisitos derivados | IDX-001 a IDX-008, IDX-011, IDX-030; cambian ING-027, QRY-011 y VAULT-004 |

## Contexto
El borrador (§5, §7) presenta `index.md` como el catálogo de la wiki que el agente actualiza en cada ingest. La issue Gitea \#14 (histórico) pregunta si debe generarlo el sistema, porque el principio de estado computado (ALC-025) desaconseja guardar como dato editable lo que se puede calcular, y un índice escrito por un LLM se desincroniza. VAULT-001 exige que `index.md` exista en la raíz de cada vault, y ALC-012 que el contenido se pueda usar sin el sistema (por ejemplo, en Gitea u Obsidian). Mientras tanto, ING-027 y QRY-011 permitían al agente modificarlo.

## Opciones consideradas
1. **Generado y versionado**: el sistema lo regenera a partir del frontmatter de las páginas en cada commit que hace en el vault. Nadie más lo escribe.
2. **Generado, no versionado**: el catálogo es un dato derivado (en `.kb/` o fuera del clon), servido por MCP y por la web. `index.md` desaparece del repositorio.
3. **Mantenido por el agente**: como en el borrador. El lint compara su contenido con las páginas reales.

## Criterios de evaluación

| Criterio | 1. Generado y versionado | 2. Generado, no versionado | 3. Mantenido por el agente |
|---|---|---|---|
| Se desincroniza | Solo por edición externa, y se detecta | Nunca | Sí, en cualquier escritura |
| Catálogo al abrir el repositorio sin el sistema (ALC-012) | Sí | No | Sí |
| Coste en tokens para el agente | Ninguno | Ninguno | Reescribir el índice en cada ingest |
| Conflictos de git | Se resuelven regenerando | Ninguno | Reales, entre textos del LLM |
| Coherencia con VAULT-004 (derivados no versionados) | Requiere una excepción explícita | Total | No aplica (no es derivado) |
| Ruido en los diffs | Una línea por página cambiada | Ninguno | Variable |

## Decisión
`index.md` lo **genera el sistema** a partir de las páginas de `wiki/` y de `vault.yaml`, y **se versiona** en el repositorio. Es la única excepción a VAULT-004. El sistema lo regenera en cada commit que hace en el vault y rechaza cualquier escritura de `index.md` desde la web o por MCP. Su formato es determinista: el mismo contenido produce siempre el mismo fichero. Un conflicto de git en `index.md` se resuelve regenerándolo, porque no contiene información propia.

## Consecuencias
- **Positivas:** el catálogo siempre coincide con las páginas cuando lo escribe el sistema. El agente ya no gasta tokens en mantenerlo. Quien abre el repositorio en Gitea u Obsidian tiene un catálogo navegable.
- **Negativas / costes asumidos:** se versiona un fichero derivado. Cada cambio de título, resumen, tipo o ruta de una página añade una línea al diff. El propietario no puede añadir texto propio al índice: la presentación del vault va en `schema/AGENTS.md` o en una página.
- **Impacto en otras secciones o issues:** §6.2 (VAULT-004 incorpora la excepción), §7.1 (ING-027) y §7.2 (QRY-011) dejan de admitir `index.md` en el conjunto de cambios; §7.3 añade la regla `index-stale` (ADR-0050); §11 (Gitea \#17 (histórico)) trata `index.md` como fichero regenerable en los conflictos; §8.2 (Gitea \#15 (histórico)) y §8.3 (Gitea \#20 (histórico)) sirven el catálogo desde los datos derivados, no desde el fichero.
