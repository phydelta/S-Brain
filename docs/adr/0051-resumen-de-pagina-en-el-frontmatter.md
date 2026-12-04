# ADR-0051 — El resumen de una página va en la clave `summary` del frontmatter

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#14 (histórico) |
| Sustituye a | — |
| Requisitos derivados | FM-025; cambian FM-022 y el esquema de §6.3.7; IDX-004 |

## Contexto
El borrador (§5) describe `index.md` como un catálogo con «una línea por página con resumen». Con ADR-0049, el índice lo genera el sistema, que necesita obtener ese resumen de forma determinista. El esquema de frontmatter es cerrado (ADR-0022), así que una clave nueva es un cambio del esquema; añadir una clave opcional no deja inválida ninguna página (FM-024).

## Opciones consideradas
1. **Clave `summary`**: clave opcional nueva, de una línea. Las reglas comunes piden al agente rellenarla.
2. **Primer párrafo del cuerpo**: el sistema toma el primer párrafo de la página y lo recorta.
3. **Sin resumen**: el índice lista solo título, tipo y ruta.

## Criterios de evaluación

| Criterio | 1. `summary` | 2. Primer párrafo | 3. Sin resumen |
|---|---|---|---|
| Calidad del resumen | La decide quien escribe | Depende de cómo empiece la página | No hay |
| Determinista | Sí | Sí, con reglas de recorte y de markdown | Sí |
| Cambio en el esquema | Clave opcional, sin migración | Ninguno | Ninguno |
| Útil fuera del índice (búsqueda, MCP, web) | Sí | Poco | No |

## Decisión
Se añade al frontmatter la clave opcional **`summary`**: un texto de una sola línea, de 1 a 200 caracteres, en el idioma de la página. El índice lo muestra después del título. Si una página no lo declara, el índice muestra solo el título. Las reglas comunes piden a los agentes declararlo en las páginas que crean o modifican.

## Consecuencias
- **Positivas:** el resumen lo escribe quien conoce la página y sirve también para el catálogo por MCP, los resultados de búsqueda y la web.
- **Negativas / costes asumidos:** las páginas existentes o escritas a mano pueden no tener resumen. Un resumen puede quedar desfasado respecto al cuerpo; eso lo vigila el lint semántico, no el sistema.
- **Impacto en otras secciones o issues:** §6.3 (FM-025, orden canónico de FM-022, esquema de §6.3.7), §6.8 (las reglas comunes incluyen la clave), §12 (Gitea \#19 (histórico): el resumen es un campo indexable).
