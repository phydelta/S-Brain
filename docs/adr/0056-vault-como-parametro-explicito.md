# ADR-0056 — El vault es un parámetro explícito de cada herramienta MCP, sin estado de sesión

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | MCP-010 |

## Contexto
El borrador (§10) habla de un «vault activo». La issue Gitea \#15 (histórico) pregunta si es estado de sesión o parámetro de cada llamada, lo que afecta a la concurrencia y a las búsquedas en varios vaults (borrador §11.5). Claude Code puede trabajar con varios vaults en la misma sesión, y las consultas pueden cruzar vaults (QRY-004).

## Opciones consideradas
1. **Parámetro explícito**: cada herramienta que actúa sobre un vault recibe `vault`. Las de lectura que admiten varios aceptan una lista, y si se omite se refieren a todos.
2. **Vault activo de sesión**: una herramienta `select_vault` fija el vault y las demás lo usan por defecto.

## Criterios de evaluación

| Criterio | 1. Parámetro explícito | 2. Vault activo |
|---|---|---|
| Riesgo de escribir en el vault equivocado | Bajo: el vault va en cada llamada | Alto: estado oculto que el agente puede olvidar |
| Llamadas independientes y reintentables | Sí | No |
| Consultas en varios vaults | Naturales | Requieren cambiar de vault o un caso especial |
| Compatibilidad con un transporte sin sesión (fuera de v1) | Total | Requiere guardar la sesión |
| Longitud de las llamadas | Un parámetro más | Menor |

## Decisión
Toda herramienta que actúa sobre un vault recibe el parámetro **`vault`**. Las herramientas de lectura que pueden abarcar varios vaults reciben **`vaults`**, una lista que, si se omite, significa todos. El servidor MCP **no guarda estado de sesión** que cambie el resultado de una llamada.

## Consecuencias
- **Positivas:** cada llamada se entiende sola, en el registro de Claude Code y en la auditoría. No hay escrituras en el vault equivocado por un estado olvidado.
- **Negativas / costes asumidos:** el agente repite el nombre del vault en cada llamada.
- **Impacto en otras secciones o issues:** §12 (Gitea \#19 (histórico): búsqueda en varios vaults con el vault de cada resultado).
