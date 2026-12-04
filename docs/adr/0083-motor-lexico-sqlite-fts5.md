# ADR-0083 — Motor léxico SQLite FTS5, con normalización y *stemming* por idioma calculados en .NET, y consulta con términos en O

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#19 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SRCH-006 a SRCH-010 |

## Contexto
La búsqueda de v1 es léxica (ADR-0079). El contenido está en castellano y en inglés, y cada página tiene un idioma (FM-009). Una búsqueda en castellano tiene que encontrar «camión» al buscar «camion» y «servidores» al buscar «servidor». El estado y los derivados van en SQLite (ADR-0070), y el backend es .NET (ADR-0013). Los tokenizadores de FTS5 no traen *stemming* para castellano (solo `porter`, para inglés), y añadir uno en C exige una extensión nativa. El agente suele buscar con varios términos y sinónimos a la vez (QRY-003).

## Opciones consideradas
Motor:
1. **SQLite FTS5** con el tokenizador `unicode61` (sin acentos ni mayúsculas) y una columna con las raíces calculadas en .NET con Snowball según el idioma de la página.
2. **SQLite FTS5 sin *stemming***: solo normalización, con búsqueda por prefijo.
3. **Lucene.NET**, con sus analizadores por idioma.

Combinación de términos:
- **a.** Todos los términos (Y).
- **b.** Cualquier término (O), ordenando por relevancia.

## Criterios de evaluación

| Criterio | 1. FTS5 + Snowball en .NET | 2. FTS5 sin *stemming* | 3. Lucene.NET |
|---|---|---|---|
| «servidores» encuentra «servidor» | Sí | Solo con prefijo | Sí |
| Piezas nuevas | Ninguna (SQLite ya está) | Ninguna | Otro formato de índice; versión estable aún en *beta* |
| Encaja con `sqlite-vec` en la Fase 2 | Mismo fichero | Mismo fichero | Índice aparte |
| Extensiones nativas | No | No | No |

| Criterio | a. Y | b. O |
|---|---|---|
| Consulta con sinónimos («vlan segmentación subred») | Casi nunca encuentra nada | Encuentra y ordena por cuántos aparecen |
| Precisión en consultas cortas | Alta | Algo menor, corregida por BM25 |

## Decisión
Se adoptan la **opción 1** y la **b**. El índice léxico es **SQLite FTS5** con `unicode61` y eliminación de diacríticos. Además del texto normalizado, cada campo tiene su versión **reducida a raíces** con el *stemmer* Snowball del idioma de la página, calculada en .NET. La consulta se reduce con los *stemmers* de todos los idiomas admitidos. Las coincidencias exactas puntúan más que las de raíz. Los términos de la consulta se combinan en **O**, y las frases entre comillas se buscan como frase. Nada de la consulta se interpreta como sintaxis de FTS5.

## Consecuencias
- **Positivas:** un solo motor y un solo fichero por vault, ampliable con vectores en la Fase 2. Buen comportamiento con acentos y flexión.
- **Negativas / costes asumidos:** el índice ocupa más (dos versiones del texto). Cambiar el analizador obliga a reconstruir el índice (SRCH-020).
- **Impacto en otras secciones o issues:** ADR-0084 (versión del analizador en el índice).
