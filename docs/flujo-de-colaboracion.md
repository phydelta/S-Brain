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
2. **Desarrollo:** antes de implementar, compilar, depurar, revisar MSBuild o analizar rendimiento en .NET, inspecciona [`dotnet/skills`](https://github.com/dotnet/skills) y carga solo los recursos pertinentes: por ejemplo, skills/plugins de .NET, web o datos. Implementa solo el alcance aceptado, mantiene las dependencias explícitas y valida el cambio con los criterios de la issue. No abre una PR salvo petición expresa ni fusiona.
3. **Tests:** antes de diseñar, generar, ejecutar, depurar o auditar pruebas .NET, inspecciona [`dotnet/skills`](https://github.com/dotnet/skills) y carga solo el mínimo conjunto de recursos de testing y de la categoría que cubre la tarea. Ejecuta la validación indicada, distingue entre fallos del cambio y limitaciones del entorno, y deja evidencia revisable.
4. **Revisión:** el propietario revisa el diff, los resultados y los efectos sobre la especificación. Si es necesario un ADR sucesor, se crea antes de fusionar.
5. **Cierre:** al aceptar el cambio, se mueve a `Done` y se cierra la issue. El propietario es quien fusiona una PR.

## Skills oficiales de .NET

- La fuente obligatoria es el catálogo oficial [`dotnet/skills`](https://github.com/dotnet/skills), que contiene skills, plugins y otros artefactos. La obligación se hereda en toda sesión de desarrollo, compilación, MSBuild, diagnóstico o tests de C#/.NET.
- Antes de actuar, se inspecciona ese catálogo y se selecciona únicamente el mínimo conjunto aplicable a la categoría de la tarea: .NET/desarrollo, tests, web, datos u otra. **No** se instala ni se carga todo el repositorio ni recursos no relacionados.
- El flujo genérico solo procede cuando no existe en `dotnet/skills` un recurso pertinente o ninguno cubre el paso requerido. El agente lo deja registrado brevemente en la issue o en su entrega («sin recurso aplicable en dotnet/skills; flujo genérico») con el motivo.
- `AGENTS.md` es la fuente común de esta regla. `.github/copilot-instructions.md` la hereda como instrucción específica del repositorio, sin duplicarla.

## Regla de gobierno

No se configuran bots, workflows externos ni automatizaciones que muevan estados. Las transiciones y las etiquetas son deliberadas para mantener una trazabilidad visible y adecuada a un solo desarrollador.

Sí se permite un workflow interno de GitHub Actions que valide mediante build y pruebas las pull requests dirigidas a `main`, sin crear servicios ni mover estados del Project. Para ejecutar localmente la suite completa:

```powershell
dotnet test SBrain.sln --nologo
```

En una PR, el resultado de este workflow se consulta en la pestaña **Actions** o en la sección **Checks**.
