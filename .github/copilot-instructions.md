# Instrucciones específicas de GitHub Copilot

- Lee y aplica [`AGENTS.md`](../AGENTS.md); es la fuente compartida por todos los agentes. Este fichero solo añade contexto específico de Copilot.
- Para toda tarea de C#/.NET, inspecciona el catálogo [`dotnet/skills`](https://github.com/dotnet/skills) y carga solo el mínimo conjunto pertinente de skills, plugins u otros artefactos para esa tarea; no cargues recursos no relacionados ni todo el repositorio. El flujo genérico solo se usa si no existe un recurso aplicable o no cubre el paso, dejando constancia breve del motivo.
- Para operaciones de GitHub, usa las herramientas disponibles de Copilot o `gh` autenticado contra `phydelta/S-Brain`.
- Respeta los formularios de `.github/ISSUE_TEMPLATE/` y no añadas reglas duplicadas aquí; las convenciones del repositorio se mantienen en `AGENTS.md`.
