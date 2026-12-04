# ADR-0082 — Búsqueda federada en v1: varios vaults en una sola lista ordenada por relevancia

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#19 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SRCH-012 |

## Contexto
El borrador (§11.5, §12) deja abierta la búsqueda federada. QRY-004 la remite a §12. El contrato de `search` ya admite una lista de vaults, todos por defecto, y exige que cada resultado indique su vault (MCP-027). Los índices son uno por vault, en su `.kb/` (ARQ-008), y no hay restricciones de lectura entre vaults (ADR-0016).

## Opciones consideradas
1. **Federada en v1**: una búsqueda sobre varios vaults devuelve una sola lista, ordenada por la puntuación de cada resultado.
2. **Vault a vault**: `search` admite un solo vault y el agente repite la búsqueda en cada uno.
3. **Federada por turnos**: se intercalan los mejores resultados de cada vault.

## Criterios de evaluación

| Criterio | 1. Lista única | 2. Vault a vault | 3. Por turnos |
|---|---|---|---|
| Coherencia con el contrato actual (`vaults`) | Total | Exige cambiarlo | Total |
| Llamadas del agente | Una | Una por vault | Una |
| Orden entre vaults | Por relevancia, aproximado (estadísticas por vault) | — | Artificial: un vault sin nada relevante ocupa los primeros puestos |
| Coste | Bajo | Nulo | Bajo |

## Decisión
Se adopta la **opción 1**. Una búsqueda sobre varios vaults devuelve **una sola lista** ordenada por la puntuación de cada resultado, sin agrupar ni intercalar por vault. Se acepta que las puntuaciones de vaults distintos sean solo aproximadamente comparables, porque cada índice tiene sus propias estadísticas.

## Consecuencias
- **Positivas:** el agente busca en todo con una llamada. QRY-004 sigue valiendo: las reglas comunes pueden pedir que empiece por un vault.
- **Negativas / costes asumidos:** el orden entre vaults de tamaños muy distintos puede no ser perfecto. El conjunto de consultas de prueba incluye consultas sobre varios vaults para vigilarlo.
- **Impacto en otras secciones o issues:** QRY-004 (nota resuelta), §8.3 (Gitea \#20 (histórico): la web usa la misma búsqueda).
