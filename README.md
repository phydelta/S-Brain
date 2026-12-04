# S-Brain

S-Brain es un sistema de conocimiento personal ("second brain") diseñado para conservar fuentes, páginas de una wiki y diagramas como markdown versionado en git, con uso humano desde una web y uso por agentes mediante MCP.

Este repositorio es público y contiene ahora la especificación del sistema y su gobierno de colaboración. **Está en fase de análisis:** el desarrollo del producto y la configuración de una factoría multiagente no empiezan hasta que `docs/especificacion.md` alcance la versión **1.0.0 (Aprobado)**.

## Estado

- Fase actual: especificación y decisiones de arquitectura.
- Versión de la especificación: 0.25.2, borrador.
- Proveedor de colaboración y remotos del producto en v1: GitHub, según [ADR-0116](docs/adr/0116-github-como-remoto-de-contenido.md).
- Idioma de colaboración: castellano.

## Documentación principal

- [Especificación del sistema](docs/especificacion.md): fuente de verdad para alcance, requisitos, arquitectura, contratos, seguridad, operación y roadmap.
- [Registro de ADR](docs/adr/README.md): decisiones aceptadas, propuestas y sustituciones.
- [Borrador histórico de arquitectura](docs/arquitectura-knowledge-base.md): referencia v0.6; no prevalece sobre la especificación.
- [Flujo ligero de colaboración](docs/flujo-de-colaboracion.md): issues, Project, labels, milestones y trabajo orquestador → desarrollo → tests.
- [Instrucciones compartidas para agentes](AGENTS.md): fuente común para trabajar en este repositorio.
- [Instrucciones específicas de Copilot](.github/copilot-instructions.md): solo contexto propio de la integración; no duplica las reglas comunes.

## Colaboración en GitHub

- Issues: [phydelta/S-Brain](https://github.com/phydelta/S-Brain/issues).
- Project: [S-Brain](https://github.com/users/phydelta/projects/3).
- Plantillas: funcionalidad, defecto y especificación en `.github/ISSUE_TEMPLATE/`.
- Estados del Project: **Backlog**, **Ready**, **In progress**, **Review** y **Done**.
- Milestones: `v0 — primera entrega usable` y `v1 — producto completo`.

Cada cambio parte de una issue con objetivo, alcance, aceptación, dependencias `Blocked by` y validación. Se mantiene una sola issue activa por agente. El propietario revisa y fusiona los cambios.

## Contribuir

1. Crea o selecciona una issue de la plantilla correspondiente.
2. Comprueba sus dependencias y evita incluir datos privados.
3. Trabaja en una rama `spec/<número-issue>-<tema>` para cambios de especificación.
4. Actualiza la sección afectada, ADR, historial, trazabilidad y matriz cuando corresponda.
5. Ejecuta la validación indicada y deja evidencia revisable.
6. Abre una PR solo cuando se haya solicitado o acordado; no fusiones sin la revisión del propietario.

Este repositorio es público. No publiques secretos, credenciales, tokens, rutas privadas ni contenido sensible de un vault.
