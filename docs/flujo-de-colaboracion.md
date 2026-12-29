# Flujo ligero de colaboración

GitHub es la única fuente de verdad del trabajo de S-Brain. La infraestructura se mantiene intencionalmente pequeña: issues, labels, milestones, PR y revisiones; sin tableros ni automatizaciones externas.

## Unidad de trabajo

- Cada cambio revisable parte de una issue.
- Cada agente activo trabaja en una sola issue.
- La issue declara `Objetivo`, `Alcance`, `Criterios de aceptación`, `Dependencias / Blocked by` y `Validación`.
- Una dependencia se escribe como `Blocked by #número`. Una issue bloqueada usa la label `blocked`.
- Una sola label `type:...` clasifica el trabajo (`feature`, `bug` o `spec`) y una label `size:...` estima S, M o L.
- `agent:ready` significa que el alcance y la aceptación están completos y no hay dependencia abierta.

## Estados del trabajo

No se usa un tablero de GitHub Projects. El estado de una issue se deduce de sus labels, su asignación y su PR, que son visibles en la propia issue:

| Estado | Cómo se reconoce |
|---|---|
| **Backlog** | Issue abierta, sin `agent:ready`, o con `blocked` por una dependencia o decisión pendiente. |
| **Ready** | Issue abierta con `agent:ready` y sin `blocked`: criterios completos, dependencias resueltas y lista para asignar. |
| **In progress** | Issue asignada a un agente o persona, con su rama de trabajo. |
| **Review** | Hay una PR abierta hacia `main` cuya descripción incluye `Closes #número`; el cambio cumple su validación local y espera revisión. |
| **Done** | Issue cerrada al fusionar la PR, tras revisar la aceptación. |

Al resolver la última dependencia de una issue, se retira `blocked` y, si su alcance está completo, se añade `agent:ready`.

Las labels `oleada-NN` agrupan issues que se pueden ejecutar en paralelo dentro de un milestone; antes de iniciar una, se consultan sus dependencias.

Los milestones agrupan incrementos funcionales, no fechas. Se consultan en la [lista de milestones](https://github.com/phydelta/S-Brain/milestones):

- `v0 — primera entrega usable`;
- `v0.1 — web con Ph4Blazor y vault de ejemplo`;
- `v1 — producto completo`;
- `v1.1 — rediseño de la web`.

## Flujo orquestador → desarrollo → tests

1. **Orquestador:** selecciona una issue `Ready` (con `agent:ready` y sin `blocked`), comprueba dependencias y la asigna a un agente, lo que la pone en `In progress`. No mantiene más de una issue activa por agente.
2. **Desarrollo:** antes de implementar, compilar, depurar, revisar MSBuild o analizar rendimiento en .NET, inspecciona [`dotnet/skills`](https://github.com/dotnet/skills) y carga solo los recursos pertinentes: por ejemplo, skills/plugins de .NET, web o datos. Implementa solo el alcance aceptado, mantiene las dependencias explícitas y valida el cambio con los criterios de la issue. Al terminar abre la PR, pero no la fusiona.
3. **Tests:** antes de diseñar, generar, ejecutar, depurar o auditar pruebas .NET, inspecciona [`dotnet/skills`](https://github.com/dotnet/skills) y carga solo el mínimo conjunto de recursos de testing y de la categoría que cubre la tarea. Ejecuta la validación indicada, distingue entre fallos del cambio y limitaciones del entorno, y deja evidencia revisable.
4. **Revisión:** el propietario revisa el diff, los resultados y los efectos sobre la especificación. Si es necesario un ADR sucesor, se crea antes de fusionar.
5. **Cierre:** al aceptar el cambio, el propietario fusiona la PR y `Closes #número` cierra la issue (`Done`). La rama se elimina automáticamente tras el merge.

## Skills oficiales de .NET

- La fuente obligatoria es el catálogo oficial [`dotnet/skills`](https://github.com/dotnet/skills), que contiene skills, plugins y otros artefactos. La obligación se hereda en toda sesión de desarrollo, compilación, MSBuild, diagnóstico o tests de C#/.NET.
- Antes de actuar, se inspecciona ese catálogo y se selecciona únicamente el mínimo conjunto aplicable a la categoría de la tarea: .NET/desarrollo, tests, web, datos u otra. **No** se instala ni se carga todo el repositorio ni recursos no relacionados.
- El flujo genérico solo procede cuando no existe en `dotnet/skills` un recurso pertinente o ninguno cubre el paso requerido. El agente lo deja registrado brevemente en la issue o en su entrega («sin recurso aplicable en dotnet/skills; flujo genérico») con el motivo.
- `AGENTS.md` es la fuente común de esta regla. `.github/copilot-instructions.md` la hereda como instrucción específica del repositorio, sin duplicarla.

## Regla de gobierno

No se configuran bots, workflows externos ni automatizaciones que cambien labels, asignaciones o estados. Las transiciones son deliberadas para mantener una trazabilidad visible y adecuada a un solo desarrollador.

Sí se permite un workflow interno de GitHub Actions que valide mediante build y pruebas las pull requests dirigidas a `main` y el resultado de cada fusión en `main`, sin crear servicios ni cambiar labels, asignaciones o estados de las issues. Para ejecutar localmente la suite completa:

```powershell
dotnet test SBrain.sln --nologo
```

En una PR, el resultado de este workflow se consulta en la pestaña **Actions** o en la sección **Checks**.
