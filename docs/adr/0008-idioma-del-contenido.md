# ADR-0008 — Idioma del contenido: por vault, con excepción por página

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#2 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-029, ALC-030, ALC-031, ALC-032 |

## Contexto
La issue Gitea \#2 (histórico) pregunta si el idioma del contenido y de los metadatos (frontmatter, `log.md`, `AGENTS.md`) es libre por vault o fijo. El propietario escribe sobre todo en castellano, que es su lengua nativa, y también en inglés, que maneja con fluidez. El idioma afecta a la búsqueda (análisis léxico, embeddings, Gitea \#19 (histórico)), al lint semántico (Gitea \#13 (histórico)) y a las instrucciones del agente (Gitea \#10 (histórico)).

## Opciones consideradas
1. **Por vault, declarado**: cada vault declara su idioma por defecto.
2. **Fijo, castellano**: todo el contenido y los metadatos van en castellano.
3. **Libre, sin declarar**: sin restricción ni declaración.

Variante de la opción 1: **a.** una página puede declarar un idioma distinto del de su vault; **b.** un único idioma por vault.

## Criterios de evaluación

| Criterio | 1a | 1b | 2 | 3 |
|---|---|---|---|---|
| Refleja el uso real (castellano mayoritario + inglés) | Sí | Obliga a separar vaults por idioma | No | Sí |
| La búsqueda y el lint saben qué idioma tratan | Sí | Sí | Sí | No |
| Coste de declarar | Bajo (solo las excepciones) | Bajo | Nulo | Nulo |

## Decisión
Cada vault declara un **idioma por defecto**. Una página **puede declarar un idioma distinto** del de su vault. Los identificadores estructurales (claves del frontmatter, valores de `type`, prefijos de las entradas de `log.md`) son **fijos e independientes del idioma**. El sistema admite como mínimo castellano (`es`) e inglés (`en`).

## Consecuencias
- **Positivas:** la búsqueda y el lint pueden aplicar el tratamiento lingüístico correcto por página. El formato estructural es el mismo en todos los vaults.
- **Negativas / costes asumidos:** hay un campo más en la configuración del vault y otro opcional en el frontmatter.
- **Impacto en otras secciones o issues:** Gitea \#5 (histórico) o Gitea \#4 (histórico) (dónde se declara el idioma del vault), Gitea \#6 (histórico) (campo de idioma en el frontmatter y formato del código), Gitea \#10 (histórico), Gitea \#13 (histórico), Gitea \#19 (histórico).
