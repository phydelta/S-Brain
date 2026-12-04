# ADR-0060 — Versionado del contrato MCP con cambios compatibles dentro de una versión mayor

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | MCP-038, MCP-039 |

## Contexto
La issue Gitea \#15 (histórico) pide versionar el contrato MCP. En v1 el cliente es Claude Code, que descubre las herramientas al conectarse y no fija una versión. Las reglas comunes (SCH-004) y los prompts se apoyan en los nombres de las herramientas, y un futuro conector remoto (ADR-0003) podría depender del contrato.

## Opciones consideradas
1. **Versión `MAYOR.MENOR` del contrato**: dentro de una versión mayor solo hay cambios compatibles (herramientas nuevas, parámetros opcionales nuevos, campos de salida nuevos). Un cambio incompatible sube la versión mayor y se registra en un ADR.
2. **Sin versión del contrato**: el contrato cambia con el sistema, que ya tiene su versión.
3. **Versión en el nombre de las herramientas** (`read_page_v2`): conviven versiones a la vez.

## Criterios de evaluación

| Criterio | 1. `MAYOR.MENOR` | 2. Sin versión | 3. En el nombre |
|---|---|---|---|
| El cliente sabe qué puede esperar | Sí | No | Sí, herramienta a herramienta |
| Coste de mantenimiento | Bajo | Ninguno | Alto: varias versiones a la vez |
| Ruido en el catálogo de herramientas | Ninguno | Ninguno | Alto |
| Detecta cambios incompatibles por descuido | Sí, con la regla de compatibilidad | No | Sí |

## Decisión
El contrato MCP tiene una versión **`MAYOR.MENOR`**, independiente de la del sistema. v1 publica la **1.0**. Una versión menor solo añade: herramientas, prompts, parámetros opcionales, campos de salida o códigos de error. Quitar o renombrar algo, hacer obligatorio un parámetro o cambiar el significado de un campo es un cambio incompatible, que sube la versión mayor y se registra en un ADR. La versión se anuncia al iniciar la sesión y en `list_vaults` y `get_instructions`.

## Consecuencias
- **Positivas:** las reglas comunes y los clientes pueden confiar en el contrato mientras no cambie la versión mayor.
- **Negativas / costes asumidos:** un cambio incompatible exige ADR, y no conviven dos versiones mayores en v1.
- **Impacto en otras secciones o issues:** §8.1 (Gitea \#24 (histórico): si hay API, su versionado puede seguir la misma regla), §15 (Gitea \#23 (histórico)).
