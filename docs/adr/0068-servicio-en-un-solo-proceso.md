# ADR-0068 — El servicio se despliega como un solo proceso con la web, la API y los procesos automáticos

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#24 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ARQ-002, ARQ-003, ARQ-010 |

## Contexto
Con ADR-0067 hay un servicio central. Falta decidir si la web Blazor (DEP-004) forma parte de ese proceso o es un cliente aparte de la API. ADR-0013 fija .NET para el backend, y DEP-006 y DEP-007 permiten auxiliares en otro runtime tras una interfaz .NET (por ejemplo, el validador de Mermaid, DEP-008).

## Opciones consideradas
1. **Un solo proceso**: una aplicación ASP.NET Core que aloja la web Blazor, la API para el MCP, el núcleo y los procesos automáticos. La web llama al núcleo en proceso.
2. **Web y servicio separados**: dos procesos o contenedores. La web usa la misma API que el MCP.

## Criterios de evaluación

| Criterio | 1. Un solo proceso | 2. Separados |
|---|---|---|
| Piezas que desplegar y vigilar | Una (más los auxiliares) | Dos |
| Coordinación entre escritores | Ninguna: un solo proceso escribe | Ninguna: solo escribe el servicio |
| La API se prueba con un cliente real | Solo con el MCP | Con la web y el MCP |
| Latencia de la web | Llamadas en proceso | Una llamada HTTP más |
| Escalar la web por separado | No (no hace falta, ADR-0006) | Sí |

## Decisión
El servicio es **un solo proceso** ASP.NET Core que aloja la web Blazor, la API de §8.1, el núcleo del vault y los procesos automáticos. La web y la API invocan las **mismas operaciones** del núcleo; la web no pasa por la API HTTP. Los auxiliares en otro runtime (DEP-006) pueden ser procesos aparte que gestiona el servicio.

## Consecuencias
- **Positivas:** despliegue mínimo, sin coordinación entre procesos y con un único escritor.
- **Negativas / costes asumidos:** un fallo del proceso deja sin web y sin MCP a la vez. La API no se ejercita desde la web, así que necesita sus propias pruebas.
- **Impacto en otras secciones o issues:** §14 (Gitea \#22 (histórico): un contenedor más los auxiliares), §13 (Gitea \#21 (histórico): disponibilidad).
