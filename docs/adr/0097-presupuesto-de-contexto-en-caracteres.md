# ADR-0097 — El coste de las operaciones con LLM se acota con presupuestos de caracteres servidos por MCP, medidos en escenarios de referencia

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-015 a NFR-018 |

## Contexto
Las operaciones con LLM solo se hacen desde Claude Code (ADR-0005) y su coste lo asume el propietario con su suscripción o su API; el servidor no tiene coste por tokens (comentario de Gitea \#21 (histórico)). El sistema no ve los tokens que consume Claude Code, pero sí controla lo que le sirve: las instrucciones (SCH-020, SCH-021), el tamaño de cada respuesta (MCP-014), la lectura por partes (ING-016) y el ingest guiado por búsqueda (ING-025). El borrador (§11.4) pide acotar el coste del lint y del ingest.

## Opciones consideradas
1. **Presupuestos de caracteres servidos por MCP**, medidos en escenarios de referencia con un vault de prueba.
2. **Presupuestos de tokens** medidos en Claude Code.
3. **Límites duros por sesión** en el servicio (cortar las respuestas al superar un total).
4. **Sin presupuesto**: solo los límites por respuesta ya fijados.

## Criterios de evaluación

| Criterio | 1. Caracteres | 2. Tokens | 3. Límite duro | 4. Ninguno |
|---|---|---|---|---|
| Lo puede medir el sistema | Sí | No: depende del modelo y del cliente | Sí, pero el contrato no tiene sesión (MCP-010) | — |
| Verificable en pruebas sin LLM | Sí, reproduciendo las llamadas del escenario | No | Sí | — |
| Riesgo de dejar una operación a medias | Ninguno | Ninguno | Alto | Ninguno |
| Detecta regresiones de coste | Sí | Sí | — | No |

## Decisión
Se adopta la **opción 1**. Cada operación con LLM tiene un presupuesto de caracteres servidos por MCP (la suma del texto de las respuestas de las herramientas y del prompt) en un escenario de referencia fijo. Los presupuestos se comprueban en las pruebas reproduciendo la secuencia de llamadas del escenario, sin LLM. Como orientación, no normativa, un token son unos 4 caracteres. El sistema no corta ninguna operación por coste.

## Consecuencias
- **Positivas:** el coste es predecible, y una regresión (una respuesta que crece, una herramienta que obliga a leer de más) se detecta en las pruebas.
- **Negativas / costes asumidos:** el presupuesto no cubre lo que el agente decide leer de más ni lo que razona: es una cota de lo que el sistema le obliga a leer.
- **Impacto en otras secciones o issues:** §7.1, §7.2 y §7.3 (escenarios de ingest, query y lint semántico), §8.2 (caracteres de cada respuesta en la traza), §13.9 (pruebas).
