# ADR-0081 — Se indexan las páginas de `wiki/`, una por documento en v1 y por secciones en la Fase 2

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#19 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SRCH-001 a SRCH-005, SRCH-029 |

## Contexto
La issue Gitea \#19 (histórico) pregunta qué se indexa (`wiki/`, texto de `raw/`, código de los diagramas, frontmatter) y con qué unidad (página completa o fragmentos). El contrato de `search` devuelve páginas, no fuentes: el texto de una fuente se lee con `read_source_text` (§8.2). `index.md` y `log.md` no son páginas (IDX-002, IDX-015). DIAG-022 pide que el texto de los diagramas sea buscable.

## Opciones consideradas
Qué se indexa:
1. **Solo las páginas de `wiki/`**, con su frontmatter y el texto de sus diagramas.
2. **Páginas y texto extraído de las fuentes de `raw/`**.

Unidad:
- **a.** Una página, un documento, con campos ponderados.
- **b.** Fragmentos por sección.

## Criterios de evaluación

| Criterio | 1. Solo `wiki/` | 2. Con fuentes |
|---|---|---|
| Encaja con el contrato de `search` | Sí | Exigiría resultados de otro tipo |
| Ruido en los resultados | Bajo: es el conocimiento sintetizado | Alto: las fuentes repiten lo que ya resume su página `source` |
| Coste de indexar | Bajo | Alto (PDF largos) |

| Criterio | a. Página | b. Secciones |
|---|---|---|
| Búsqueda léxica (BM25) | Buena: el campo pesa | Similar |
| Búsqueda vectorial | Mala en páginas largas (un vector diluye el contenido) | Buena |
| Complejidad | Baja | Media |

## Decisión
Se indexan **solo las páginas de `wiki/`**: título, resumen, etiquetas, encabezados, cuerpo y, en un campo propio, el texto de los bloques Mermaid. No se indexan `index.md`, `log.md`, `schema/`, `vault.yaml` ni `raw/`. En v1 la unidad es **la página**, con campos ponderados. En la Fase 2, los vectores se calculan **por secciones**, y cada página puntúa por su mejor sección.

## Consecuencias
- **Positivas:** resultados limpios, coherentes con el contrato. La página `source` hace de puerta de entrada a cada fuente.
- **Negativas / costes asumidos:** una fuente pendiente de ingerir no aparece en la búsqueda; se ve con `list_sources` (ING-018).
- **Impacto en otras secciones o issues:** buscar dentro de las fuentes queda fuera de v1 (§12.7); exigiría ampliar el contrato con una versión menor (MCP-039).
