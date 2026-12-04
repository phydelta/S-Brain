# ADR-0065 — Una propuesta se aprueba o se rechaza tal cual, sin editarla

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#16 (histórico) |
| Sustituye a | — |
| Requisitos derivados | PERM-020, PERM-024 |

## Contexto
ING-031 deja a Gitea \#16 (histórico) decidir si el propietario puede modificar una propuesta antes de aprobarla. ALC-027 exige que cada commit indique si lo originó el propietario o un agente, y FM-021 cuenta la aprobación como revisión.

## Opciones consideradas
1. **Aprobar o rechazar**: la propuesta se aprueba tal cual, con autoría del agente, o se rechaza con un motivo opcional. Para retocarla, se aprueba y después se edita.
2. **Editar y aprobar**: el propietario ajusta los ficheros en la web y aprueba el resultado.

## Criterios de evaluación

| Criterio | 1. Aprobar o rechazar | 2. Editar y aprobar |
|---|---|---|
| Autoría limpia en git (ALC-027) | Sí: el commit es del agente y la edición posterior, del propietario | Mezclada en un solo commit |
| Comodidad para un retoque menor | Dos pasos | Un paso |
| El agente aprende del rechazo | Sí, con el motivo | No ve qué se cambió |
| Validación | La de la propuesta | Repetirla sobre lo editado |

## Decisión
El propietario **aprueba** una propuesta tal cual o la **rechaza**, con un motivo opcional que el agente puede leer. La web **no** permite modificar una propuesta. Para hacer un retoque, el propietario la aprueba y después edita la página, que queda en un commit suyo. Un rechazo es definitivo: para reintentar, el agente hace una propuesta nueva.

## Consecuencias
- **Positivas:** cada commit tiene un único autor, y el historial muestra qué propuso el agente y qué corrigió el propietario.
- **Negativas / costes asumidos:** un retoque menor exige aprobar y luego editar.
- **Impacto en otras secciones o issues:** §8.3 (Gitea \#20 (histórico): pantalla de revisión), §11 (Gitea \#17 (histórico): *trailers* de aprobación).
