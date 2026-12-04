# ADR-0059 — Borrar y retirar por MCP se confirman en dos pasos con un token

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | MCP-032, MCP-033 |

## Contexto
VAULT-019 y BIN-014 exigen mostrar las referencias entrantes y pedir una confirmación explícita antes de borrar una página o retirar una fuente. Por la web, la confirmación es un diálogo. Por MCP, quien pide la operación es el agente, pero la consecuencia (referencias rotas en otras páginas) la tiene que aceptar el propietario. Si la operación se confirma directamente o queda como propuesta lo decide la política de §9 (Gitea \#16 (histórico), ADR-0057).

## Opciones consideradas
1. **Dos pasos con token**: la primera llamada no cambia nada: devuelve el impacto y un token de un solo uso y vida corta. La segunda, con el token, ejecuta. Las reglas comunes obligan al agente a enseñar el impacto al propietario y esperar su conformidad.
2. **Siempre como propuesta**: por MCP, borrar o retirar nunca es directo; el propietario lo confirma en la web.
3. ***Elicitation* de MCP**: el servidor pide la confirmación directamente al humano con la función de *elicitation* del protocolo.

## Criterios de evaluación

| Criterio | 1. Dos pasos | 2. Siempre propuesta | 3. *Elicitation* |
|---|---|---|---|
| El impacto se muestra antes de actuar | Sí | Sí, en la web | Sí |
| La confirmación es del propietario | Por las reglas comunes; el sistema no lo puede comprobar | Sí | Sí |
| Depende de funciones del cliente | No | No | Sí |
| Fluidez en la sesión de Claude Code | Alta | Baja: hay que ir a la web | Alta |
| Impide confirmar sobre un impacto que ya cambió | Sí, el token caduca si cambia | Lo resuelve §9 | Sí |

## Decisión
`delete_page` y `retire_source` funcionan en **dos pasos**. Sin token, la herramienta no cambia nada y devuelve el impacto (las referencias entrantes de todos los vaults) y un **token de confirmación** de un solo uso, ligado a la operación, al objeto y a la versión del vault, que caduca a los 10 minutos. Con el token, la herramienta ejecuta la operación según la política de §9. Las reglas comunes **deben** indicar al agente que muestre el impacto al propietario y que no envíe el token sin su conformidad explícita en la sesión.

## Consecuencias
- **Positivas:** funciona con cualquier cliente MCP, y el impacto que se confirma es el vigente.
- **Negativas / costes asumidos:** el sistema no puede distinguir si confirmó el propietario o el agente por su cuenta. Lo mitigan las reglas comunes, la autoría en git (ALC-027) y la política de §9, que puede exigir propuesta para estas operaciones.
- **Impacto en otras secciones o issues:** §6.8 (reglas comunes), §9 (Gitea \#16 (histórico): política para borrar y retirar desde un agente). La *elicitation* se puede añadir en una versión menor del contrato si el cliente la soporta.
