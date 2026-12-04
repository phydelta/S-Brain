# ADR-0100 — Observabilidad con registros estructurados, una traza por operación y una página de estado en la web

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-036 a NFR-042 |

## Contexto
El sistema es mono-usuario y corre en un servidor doméstico (ADR-0006, ADR-0095). Hay dos procesos propios: el servicio y el proceso MCP local (ARQ-002, ARQ-004). Ya existen el registro de eventos de seguridad (SEC-044), el estado de los repositorios en la web (UI-055) y un estado sin credencial para la comprobación de salud (API-010). Los registros no pueden llevar contenido (SEC-042). El propietario no tiene por qué tener una pila de monitorización.

## Opciones consideradas
1. **Registros + página de estado + salud**: registros estructurados con una traza por operación, página de estado en la web y comprobación de salud; métricas OpenTelemetry opcionales.
2. **Lo anterior con métricas obligatorias** (Prometheus u OpenTelemetry).
3. **Solo registros** y comprobación de salud.

## Criterios de evaluación

| Criterio | 1. Registros + estado | 2. Con métricas | 3. Solo registros |
|---|---|---|---|
| Útil sin infraestructura adicional | Sí | Sí, pero hay que mantener el endpoint | A medias: hay que leer ficheros |
| Señales de escala visibles (ADR-0096) | Sí | Sí | No |
| Diagnóstico de una operación del agente | Sí, por su identificador | Sí | Sí |
| Coste | Moderado | Mayor | Bajo |

## Decisión
Se adopta la **opción 1**. El servicio y el proceso MCP escriben registros estructurados en JSON, sin contenido. Cada petición lleva un identificador de correlación que el proceso MCP envía a la API, y el servicio registra una traza por operación con canal, operación, vault, actor, duración, código de resultado y caracteres de la respuesta. La web tiene una página de estado con la salud de cada parte, los tiempos por operación, la última copia, el espacio en disco y las señales de escala. El servicio **PUEDE** exponer métricas OpenTelemetry, desactivadas por defecto.

## Consecuencias
- **Positivas:** el propietario diagnostica sin herramientas externas; las trazas alimentan las señales de escala (ADR-0096) y la medida de los presupuestos (ADR-0097).
- **Negativas / costes asumidos:** hay que guardar 30 días de trazas en la base del estado.
- **Impacto en otras secciones o issues:** API-010 (el estado sin credencial no se amplía), §8.3.5 (página de estado), §14 (Gitea \#22 (histórico): destino y rotación de los registros).
