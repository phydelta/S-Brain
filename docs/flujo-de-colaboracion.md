# Flujo ligero de colaboración

GitHub es la única fuente de verdad del trabajo de S-Brain. La infraestructura se mantiene intencionalmente pequeña: issues, un Project, labels, milestones y revisiones; sin automatizaciones externas.

## Unidad de trabajo

- Cada cambio revisable parte de una issue.
- Cada agente activo trabaja en una sola issue.
- La issue declara `Objetivo`, `Alcance`, `Criterios de aceptación`, `Dependencias / Blocked by` y `Validación`.
- Una dependencia se escribe como `Blocked by #número`. Una issue bloqueada usa la label `blocked`.
- Una sola label `type:...` clasifica el trabajo (`feature`, `bug` o `spec`) y una label `size:...` estima S, M o L.
- `agent:ready` significa que el alcance y la aceptación están completos y no hay dependencia abierta.

## Project y estados

El [Project S-Brain](https://github.com/users/phydelta/projects/3) usa el campo **Flujo**:

1. **Backlog**: trabajo identificado, todavía no preparado.
2. **Ready**: criterios completos, dependencias resueltas y listo para asignar.
3. **In progress**: una issue activa y asignada a un agente.
4. **Review**: el cambio cumple su validación local y espera revisión.
5. **Done**: la aceptación se ha revisado y el cambio está cerrado.

Los milestones agrupan incrementos funcionales, no fechas:

- `v0 — primera entrega usable`;
- `v1 — producto completo`.

## Flujo orquestador → desarrollo → tests

1. **Orquestador:** selecciona una issue `Ready`, comprueba dependencias y asigna un agente. Mueve la issue a `In progress`. No mantiene más de una issue activa por agente.
2. **Desarrollo:** implementa solo el alcance aceptado, mantiene las dependencias explícitas y valida el cambio con los criterios de la issue. No abre una PR salvo petición expresa ni fusiona.
3. **Tests:** ejecutan la validación indicada en la issue, distinguen entre fallos del cambio y limitaciones del entorno, y dejan evidencia revisable.
4. **Revisión:** el propietario revisa el diff, los resultados y los efectos sobre la especificación. Si es necesario un ADR sucesor, se crea antes de fusionar.
5. **Cierre:** al aceptar el cambio, se mueve a `Done` y se cierra la issue. El propietario es quien fusiona una PR.

## Regla de gobierno

No se configuran bots, workflows externos ni automatizaciones que muevan estados. Las transiciones y las etiquetas son deliberadas para mantener una trazabilidad visible y adecuada a un solo desarrollador.
