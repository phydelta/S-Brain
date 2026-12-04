# ADR-0052 — Sin índices por carpeta: la navegación jerárquica la dan el MCP y la web

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#14 (histórico) |
| Sustituye a | — |
| Requisitos derivados | IDX-012 a IDX-014 |

## Contexto
El borrador (§11.1) propone índices jerárquicos cuando el vault crece: un `index.md` raíz con los dominios y un `_index.md` por subcarpeta, para que el agente descienda nivel a nivel en vez de leer un catálogo enorme. Con ADR-0049 el índice lo genera el sistema, y el agente accede al vault por MCP, no leyendo ficheros. VAULT-015 reserva los nombres que empiezan por `_` para ficheros del sistema.

## Opciones consideradas
1. **Solo vía MCP y web**: un único `index.md`, agrupado por carpeta. La navegación nivel a nivel la ofrecen el MCP (catálogo filtrable por carpeta y profundidad) y la web, a partir de los datos derivados.
2. **`_index.md` con umbral**: por encima de N páginas, `index.md` solo lista carpetas y cada subcarpeta tiene su `_index.md` generado.
3. **`_index.md` siempre**: cada subcarpeta de `wiki/` tiene su `_index.md` generado.

## Criterios de evaluación

| Criterio | 1. MCP y web | 2. Con umbral | 3. Siempre |
|---|---|---|---|
| Contexto del agente con cientos de páginas | Resuelto por MCP | Resuelto por ficheros | Resuelto por ficheros |
| Ficheros generados en `wiki/` | Ninguno | Uno por carpeta, a partir del umbral | Uno por carpeta |
| Cambio de modo y migración | No hay | Al cruzar el umbral | No hay |
| Navegación sin el sistema | Un fichero largo, agrupado | Por niveles | Por niveles |
| Excepciones en VAULT-010 (`wiki/` solo admite páginas) | Ninguna | Sí | Sí |

## Decisión
En v1 el sistema genera **un único `index.md`** por vault, agrupado por carpeta, y **no** genera `_index.md` ni otros índices por carpeta. La navegación por niveles la ofrecen el MCP, con un catálogo filtrable por carpeta y profundidad, y la web. Los nombres que empiezan por `_` siguen reservados (VAULT-015).

## Consecuencias
- **Positivas:** sin umbral, sin migración y sin ficheros generados dentro de `wiki/`. El agente obtiene solo la parte del catálogo que necesita.
- **Negativas / costes asumidos:** sin el sistema, un vault grande tiene un `index.md` largo. Se puede navegar igualmente por las carpetas del repositorio.
- **Impacto en otras secciones o issues:** §8.2 (Gitea \#15 (histórico): herramienta de catálogo con filtros), §8.3 (Gitea \#20 (histórico): navegación por carpetas), §7.2 (QRY-003: orientarse con el catálogo).
