# ADR-0079 — Búsqueda léxica en v1; la búsqueda híbrida es una Fase 2 que se planifica al cruzar un umbral

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#19 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SRCH-024 a SRCH-028 |

## Contexto
El borrador (§9, §11.2, §12) propone empezar con búsqueda de texto (Fase 1) y adelantar la híbrida (Fase 2: léxica + vectorial) solo si se va a migrar mucho contenido. La issue Gitea \#19 (histórico) pide cuantificarlo. El propietario estima que migrará **menos de 300 páginas** al empezar. La búsqueda es el punto de entrada del agente (QRY-003, ING-025), y su contrato no cambia al cambiar el motor (ALC-011, MCP-027).

## Opciones consideradas
1. **Léxica en v1 y Fase 2 al cruzar un umbral**: v1 sale con búsqueda de texto completo. La Fase 2 se especifica ya, con versión `Futuro`, y se planifica cuando aparezca una señal medible.
2. **Híbrida desde v1**.
3. **Sin índice en v1**: recorrer los ficheros (grep) en cada búsqueda.

## Criterios de evaluación

| Criterio | 1. Léxica + umbral | 2. Híbrida en v1 | 3. Sin índice |
|---|---|---|---|
| Calidad con < 300 páginas | Suficiente | Algo mejor en sinónimos | Suficiente, sin orden por relevancia |
| Coste de v1 | Bajo | Modelo, vectores, fusión, evaluación | Mínimo |
| Escala | Miles de páginas | Miles de páginas | Lineal en cada búsqueda |
| Riesgo de rehacer | Ninguno: mismo contrato e índice ampliable | — | Rehacer al añadir índice |

## Decisión
Se adopta la **opción 1**. En v1 la búsqueda es **léxica**, con índice de texto completo, normalización y *stemming* (ADR-0083). La **Fase 2** (búsqueda híbrida) queda especificada con versión `Futuro`, y **se planifica** cuando se dé alguna de estas señales:
- la instalación supera las **1 000 páginas**;
- más del **20 %** de las búsquedas de los últimos 30 días no devuelven resultados;
- el propietario lo pide porque las búsquedas por concepto o por sinónimo fallan.

Para medir las señales, el sistema cuenta las búsquedas y las que no devuelven resultados. Un conjunto de consultas de prueba fija la calidad mínima de v1 y servirá para evaluar la Fase 2.

## Consecuencias
- **Positivas:** v1 más sencilla, sin modelo. La Fase 2 llega sin cambiar el contrato ni el formato del contenido (ALC-011).
- **Negativas / costes asumidos:** en v1, una búsqueda por un sinónimo que no aparece en la página no la encuentra. Lo compensan las reglas comunes, que piden al agente buscar también con sinónimos (QRY-003).
- **Impacto en otras secciones o issues:** §15 (Gitea \#23 (histórico): la Fase 2 en el roadmap), §13 (Gitea \#21 (histórico): hardware de referencia para los tiempos), §8.3 (Gitea \#20 (histórico): estadísticas en la web).
