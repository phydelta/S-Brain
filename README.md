# S-Brain

S-Brain es un sistema de conocimiento personal ("second brain") que conserva fuentes, páginas de una wiki y diagramas como markdown versionado en git, con uso humano desde una web y uso por agentes mediante MCP.

Este repositorio es público y contiene la especificación aprobada del sistema, su gobierno de colaboración y la implementación, que avanza por issues.

## Estado

- Especificación: aprobada. Su versión, que es independiente de la del sistema, está en su cabecera.
- Versión del sistema: 1.0.0.
- v0 (`v0 — primera entrega usable`): entregado. Núcleo del vault, servicio ASP.NET con API HTTP, adaptador MCP, web mínima en Blazor y despliegue con Docker.
- `v0.1 — web con Ph4Blazor y vault de ejemplo`: entregado. La web usa la librería de componentes Ph4Blazor y hay un vault de ejemplo completo desplegable con Docker.
- `v1 — producto completo`: entregado en la 1.0.0. Añade las propuestas y la política de escritura, renombrar, borrar y retirar, el lint semántico y la web completa. Las pruebas de rendimiento en el hardware de referencia (AC1-07) siguen pendientes.
- Colaboración: GitHub. Repositorios de contenido: GitHub o Gitea, según [ADR-0123](docs/adr/0123-gitea-como-proveedor-de-contenido.md).
- Idioma de colaboración: castellano.

## Documentación principal

- [Especificación del sistema](docs/especificacion.md): fuente de verdad para alcance, requisitos, arquitectura, contratos, seguridad, operación y roadmap.
- [Registro de ADR](docs/adr/README.md): decisiones aceptadas, propuestas y sustituciones.
- [Borrador histórico de arquitectura](docs/arquitectura-knowledge-base.md): referencia v0.6; no prevalece sobre la especificación.
- [Flujo ligero de colaboración](docs/flujo-de-colaboracion.md): issues, labels, milestones, estados y trabajo orquestador → desarrollo → tests.
- [Manual de operación](docs/operacion.md): HTTPS, secretos, copias, restauración y bundles.
- [Instrucciones compartidas para agentes](AGENTS.md): fuente común para trabajar en este repositorio.
- [Instrucciones específicas de Copilot](.github/copilot-instructions.md): solo contexto propio de la integración; no duplica las reglas comunes.
- [Instrucciones específicas de Claude Code](CLAUDE.md): reparto con los subagentes de desarrollo y pruebas (`.claude/agents/`) y skills de .NET por área; importa `AGENTS.md` sin duplicarlo.

## Colaboración en GitHub

- Issues: [phydelta/S-Brain](https://github.com/phydelta/S-Brain/issues).
- Milestones: [lista de milestones](https://github.com/phydelta/S-Brain/milestones), que agrupan incrementos funcionales.
- Plantillas: funcionalidad, defecto y especificación en `.github/ISSUE_TEMPLATE/`.
- El estado de cada issue se lee de sus labels, su asignación y su PR, según [el flujo de colaboración](docs/flujo-de-colaboracion.md#estados-del-trabajo).

Cada cambio parte de una issue con objetivo, alcance, aceptación, dependencias `Blocked by` y validación. Se mantiene una sola issue activa por agente. El propietario revisa y fusiona los cambios.

## Contribuir

1. Crea o selecciona una issue de la plantilla correspondiente.
2. Comprueba sus dependencias y evita incluir datos privados.
3. Trabaja en una rama `spec/issue-<número>-<tema>` para cambios de especificación.
4. Actualiza la sección afectada, ADR, historial, trazabilidad y matriz cuando corresponda.
5. Ejecuta la validación indicada y deja evidencia revisable.
6. Abre una PR solo cuando se haya solicitado o acordado; no fusiones sin la revisión del propietario.

## Solución .NET

La solución `SBrain.sln` usa .NET 11 y contiene:

| Proyecto | Contenido |
|---|---|
| [`src/SBrain.Vault`](src/SBrain.Vault) | Núcleo del vault: marcador `vault.yaml`, descubrimiento, páginas y frontmatter, wikilinks, citas y backlinks, fuentes y Git LFS, diagramas Mermaid, `index` y `log`, búsqueda léxica, lint determinista y semántico y sincronización. |
| [`src/SBrain.Service`](src/SBrain.Service) | Servicio ASP.NET Core: estado SQLite, API HTTP `/api/v1/`, web Blazor del propietario, seguridad y copias. |
| [`src/SBrain.Mcp`](src/SBrain.Mcp) | Adaptador MCP local `sbrain-mcp` (stdio) que traduce herramientas y prompts a la API HTTP. |
| `tests/SBrain.Vault.Tests` | Pruebas de todos los proyectos. |

Para restaurar, compilar y ejecutar todas las pruebas en una sola orden:

```powershell
dotnet test SBrain.sln --nologo
```

Las pruebas usan fixtures locales y no acceden a la red. La representación de Mermaid necesita Node.js; la compilación instala sus dependencias en `src/SBrain.Vault/Diagrams/Engine` con `npm ci` la primera vez.

Las pull requests dirigidas a `main` ejecutan el workflow **PR validation**, que restaura la solución y ejecuta todas las pruebas existentes sin filtros. El resultado se consulta en la pestaña **Actions** de la PR o en la sección **Checks** de la página de la pull request. El mismo workflow se repite sobre `main` después de cada fusión.

Este repositorio es público. No publiques secretos, credenciales, tokens, rutas privadas ni contenido sensible de un vault.

## Despliegue y operación

La demostración Docker levanta en una sola orden S-Brain con la web y el vault de ejemplo «Huerto urbano» (`deploy/docker-demo`). Solo necesita Docker con Compose v2; no hace falta .NET ni Node.js en la máquina, ni credenciales de ningún registro de paquetes.

```powershell
docker compose up --build
```

Abre `http://localhost:8080` e inicia sesión con la contraseña de `deploy/docker-demo/owner-password.txt`.

> **Solo para demostración.** Esa contraseña es pública y la demo se sirve por HTTP sin cifrar. No la uses con datos reales ni la expongas fuera de tu máquina.

Para usar otro puerto, define `SBRAIN_DEMO_PORT` (por ejemplo, `SBRAIN_DEMO_PORT=8081`). El reinicio, el borrado y la prueba de humo están en [la sección de la demo del manual de operación](docs/operacion.md#demostración-local).

Para una instalación real, parte de [`deploy/docker-compose.yml`](deploy/docker-compose.yml) y sigue [el manual de operación](docs/operacion.md): instalación, HTTPS, secretos, copias, restauración y bundles.
