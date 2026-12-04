# ADR-0058 — El servidor MCP ofrece herramientas y prompts, sin resources en v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | MCP-008, MCP-036 |

## Contexto
MCP ofrece tres primitivas de servidor: herramientas (*tools*), que invoca el modelo; *resources*, que el cliente adjunta al contexto; y *prompts*, plantillas que el usuario elige (en Claude Code, como comandos `/mcp__<servidor>__<prompt>`). La issue Gitea \#15 (histórico) pregunta si exponer `AGENTS.md` o `index.md` como resources y los flujos como prompts. En Gitea \#1 (histórico), el propietario pidió valorar prompts con los flujos de ingest, query y lint.

## Opciones consideradas
1. **Herramientas y prompts**: todo el acceso a datos por herramientas; prompts para los flujos de ingest, query y lint.
2. **Herramientas, prompts y resources**: además, instrucciones y páginas como resources.
3. **Solo herramientas**: los flujos se describen solo en las reglas comunes (SCH-004).

## Criterios de evaluación

| Criterio | 1. Tools + prompts | 2. + resources | 3. Solo tools |
|---|---|---|---|
| Un único camino para leer cada dato | Sí | No: herramientas y resources | Sí |
| El propietario lanza un flujo con un comando | Sí | Sí | No: lo pide en lenguaje natural |
| Superficie que mantener y probar | Media | Mayor | Menor |
| Las instrucciones llegan al agente antes de operar | Por el prompt y por `get_instructions` | Además, adjuntando el resource | Solo por `get_instructions` |

## Decisión
En v1 el servidor MCP declara **herramientas** y **prompts**, y **no** declara resources. Hay un prompt por flujo: `ingest`, `query` y `lint`. Cada uno recibe el vault y lo propio del flujo, y devuelve un mensaje que pide al agente obtener las instrucciones del vault y seguir el flujo de las reglas comunes.

## Consecuencias
- **Positivas:** el propietario arranca un ingest o un lint con un comando. Cada dato tiene un solo camino de lectura.
- **Negativas / costes asumidos:** no se puede adjuntar una página con `@` desde Claude Code; el agente la lee con `read_page`.
- **Impacto en otras secciones o issues:** §6.8 (los prompts se generan desde las reglas comunes, SCH-004).
