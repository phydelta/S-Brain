# ADR-0089 — Grafo local por defecto en cada página y grafo de vault con filtros y un límite de nodos

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-027, UI-028 |

## Contexto
El borrador (§8, §11.6) incluye en v1 una vista de grafo (páginas como nodos; wikilinks y citas como aristas) y advierte que, con miles de nodos, el grafo global deja de ser útil. Propone como vista por defecto el grafo local (1-2 saltos), con filtros. Las referencias son estado calculado (LNK-015, LNK-016).

## Opciones consideradas
1. **Grafo local por defecto** en cada página, y un **grafo del vault** con filtros y un límite de nodos.
2. **Solo grafo global** del vault.
3. **Sin grafo en v1**: bastan los enlaces entrantes.

## Criterios de evaluación

| Criterio | 1. Local + vault | 2. Solo global | 3. Sin grafo |
|---|---|---|---|
| Útil con miles de páginas | Sí | No | — |
| Ver el contexto de una página | Sí | Difícil | Solo con la lista de enlaces entrantes |
| Ver la forma del vault | Sí, filtrado | Sí | No |
| Coste | Medio | Medio | Nulo |

## Decisión
Se adopta la **opción 1**. Cada página ofrece su **grafo local**, de 1 salto por defecto y ampliable a 2. Cada vault ofrece un **grafo del vault** con filtros por tipo, carpeta y etiqueta, que agrupa los nodos por carpeta y que se niega a dibujar más de **2 000 nodos** sin filtrar antes. Los nodos son páginas y fuentes; las aristas, enlaces, `based_on` y citas. La librería de dibujo se sirve con la web, sin internet (SEC-037), e integrada por interop (DEP-005).

## Consecuencias
- **Positivas:** el grafo sigue siendo útil al crecer el vault.
- **Negativas / costes asumidos:** una librería de grafos más que mantener.
- **Impacto en otras secciones o issues:** §13 (Gitea \#21 (histórico): tiempo de dibujo).
