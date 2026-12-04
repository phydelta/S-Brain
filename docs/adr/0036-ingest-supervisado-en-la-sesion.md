# ADR-0036 — El ingest se supervisa en la sesión de Claude Code; sin lote en v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#11 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ING-004, ING-018, ING-021, ING-022 |

## Contexto
El borrador (§7) fija el **ingest supervisado** como modo por defecto: una fuente cada vez, y el humano revisa antes de continuar. La issue Gitea \#11 (histórico) pregunta cómo se materializa esa revisión con un agente que opera por MCP.

En Gitea \#1 (histórico) se decidió que el ingest lo ejecuta solo Claude Code vía MCP (ADR-0005): el propietario sube la fuente desde la web, queda pendiente y Claude Code la descubre y la ingiere. Claude Code corre en local y el propietario está en la sesión (ADR-0003). Además, todo lo que escribe un agente queda como **no revisado** hasta que el propietario lo revisa (FM-021), y la política de escritura directa o propuesta se decide en §9 (Gitea \#16 (histórico)).

## Opciones consideradas
1. **Supervisión en la sesión y política de §9**: el propietario supervisa en la conversación con Claude Code. El agente presenta el plan y el resultado de cada fuente y no pasa a la siguiente sin indicación. El sistema solo aplica la política de §9 y el estado «no revisada».
2. **Siempre como propuesta**: todo ingest se entrega como propuesta que el propietario aprueba en la web, sea cual sea la política de §9.
3. **Confirmación explícita en el sistema**: el sistema exige una confirmación del propietario (por ejemplo, un código que da la web) antes de confirmar cada ingest.

## Criterios de evaluación

| Criterio | 1. En la sesión | 2. Siempre propuesta | 3. Confirmación |
|---|---|---|---|
| Fricción para el propietario | Baja | Alta: salta a la web en cada fuente | Media |
| Control antes de confirmar | El que ejerza el propietario en la sesión | Total | Total |
| Coherencia con §9 | Total: §9 decide | Ignora la política | Añade un segundo mecanismo |
| Trazabilidad posterior | «No revisada» (FM-021) | Aprobación registrada | Confirmación registrada |
| Comprobable por el sistema | No | Sí | Sí |

## Decisión
- La supervisión ocurre **en la sesión de Claude Code**. Las reglas comunes (SCH-004) indican al agente que ingiera solo las fuentes que pida el propietario, una cada vez, que presente el plan antes de enviar los cambios y que no pase a la siguiente fuente sin indicación.
- El sistema **no añade** un mecanismo de confirmación propio. Aplica la política de §9 (escritura directa o propuesta) y calcula las páginas no revisadas (FM-021).
- Cada petición de ingest se refiere a **una sola fuente**. En v1 no hay ingest en lote.
- El traspaso desde la web es la lista de pendientes. Al subir una fuente, el propietario puede dejar una **nota de ingest** para el agente, que se guarda en el mensaje del commit de registro y no en un fichero del vault.

## Consecuencias
- **Positivas:** el flujo habitual (subir en la web, pedir a Claude Code que ingiera) no tiene pasos extra. Si el propietario quiere revisión obligatoria, la configura en §9 sin cambiar el ingest.
- **Negativas / costes asumidos:**
  - El sistema no puede comprobar que hubo supervisión: un agente que no siga las reglas puede encadenar ingests. Lo mitigan §9 y el estado «no revisada».
  - La nota de ingest solo existe en el historial de git. Si se hace un *squash* del historial, se pierde.
- **Impacto en otras secciones o issues:** §6.8 (las reglas comunes describen el flujo supervisado), §8.2 (Gitea \#15 (histórico): lista de pendientes con la nota), §8.3 (Gitea \#20 (histórico): campo de nota al subir), §9 (Gitea \#16 (histórico)).

## Notas
Condiciones para habilitar un ingest en lote más adelante, en un ADR que sustituya a este: que exista el lint semántico (Gitea \#13 (histórico)); que la política de §9 obligue a entregar como propuesta lo ingerido en lote; y que haya experiencia suficiente con el ingest supervisado para saber qué tipos de fuente no necesitan supervisión.
