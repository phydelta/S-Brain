# ADR-0008 — Idioma del contenido: por vault, con excepción por página

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | #2 |
| Sustituye a | — |
| Requisitos derivados | ALC-029, ALC-030, ALC-031, ALC-032 |

## Contexto
La issue #2 pregunta si el idioma del contenido y de los metadatos (frontmatter, `log.md`, `AGENTS.md`) es libre por vault o fijo. El propietario escribe sobre todo en castellano, que es su lengua nativa, y también en inglés, que maneja con fluidez. El idioma afecta a la búsqueda (análisis léxico, embeddings, #19), al lint semántico (#13) y a las instrucciones del agente (#10).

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
- **Impacto en otras secciones o issues:** #5 o #4 (dónde se declara el idioma del vault), #6 (campo de idioma en el frontmatter y formato del código), #10, #13, #19.
