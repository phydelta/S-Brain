# S-Brain

Repositorio público del producto de conocimiento personal ("second brain") versionado en git. La especificación 1.0.0 está aprobada y gobierna el desarrollo de v0 y v1.

**Fase actual: v0 entregado; en curso v0.1 (web con Ph4Blazor y vault de ejemplo).** El desarrollo está autorizado, pero solo se inicia desde una issue técnica preparada y asignada. No implementes código ni configures una factoría multiagente sin una solicitud o issue explícita.

## Idioma

Todo el trabajo se realiza en castellano: documentación, issues, PR, mensajes de commit, plantillas y respuestas.

## Repositorio y colaboración

- La fuente de verdad es GitHub: `phydelta/S-Brain`, con remoto `origin` en `https://github.com/phydelta/S-Brain.git`.
- Se usan las herramientas de GitHub y `gh` para issues, PR, milestones y operaciones del repositorio.
- Todo cambio del repositorio nace en una issue cuando el trabajo lo requiera. La numeración y las referencias cruzadas usan `#<número>`.
- Ramas: `spec/issue-<número>-<tema>` para la especificación, `feature/issue-<número>-<tema>` y `fix/issue-<número>-<tema>` para lo demás; sin issue, `feature/<tema>`, y `chore/<tema>` para mantenimiento. Las PR se dirigen a `main`.
- Solo el propietario revisa, aprueba y fusiona. No fusiones tú.
- Este repositorio es público: nunca añadas secretos, credenciales, datos personales, rutas privadas ni contenido de los vaults del propietario. Antes de publicar, revisa el diff completo.
- Cada tarea termina con su rama publicada y una PR abierta contra `main`.

## Documentos

- `docs/especificacion.md`: fuente de verdad de los requisitos y decisiones vigentes.
- `docs/arquitectura-knowledge-base.md`: borrador histórico v0.6. Si contradice la especificación o un ADR vigente, no prevalece.
- `docs/adr/`: registro de decisiones, gobernado por `docs/adr/README.md`.
- `docs/estilo-web.md`: paleta, tipografía y reglas de uso del rediseño de la web (versión `Futuro`).
- `docs/flujo-de-colaboracion.md`: labels, milestones, estados del trabajo y flujo orquestador → desarrollo → tests.

## Proceso de cambio de la especificación

1. Vincular el trabajo con una issue de GitHub. La antigua meta #1 está cerrada; los cambios posteriores usan issues nuevas.
2. Trabajar en una rama `spec/issue-<número>-<tema>` cuando se vaya a publicar la propuesta.
3. Actualizar, cuando aplique, la sección afectada, los ADR, el historial de versiones (§0.1), la trazabilidad (Anexo A) y la matriz de requisitos (Anexo B).
4. Validar con búsquedas cruzadas que no queden requisitos, ADR o ejemplos contradictorios.

La especificación 1.0.0 está aprobada. A partir de ahora, MAYOR cambia requisitos incompatibles, MENOR amplía requisitos y PARCHE corrige redacción sin cambiar significado.

## Desarrollo

- Antes de implementar, lee la issue y su alcance, dependencias, criterios y validación.
- Una sesión de desarrollo trabaja en una sola issue técnica y no amplía su alcance sin decisión.
- Sigue el orden de construcción de `docs/especificacion.md` §15.5: núcleo del vault primero, luego servicio, API/MCP/web y operaciones de despliegue.
- Añade pruebas junto al cambio que introducen o corrigen comportamiento; no sustituyas la evidencia técnica por la aprobación documental.
- Antes de toda tarea de C#/.NET, los agentes de desarrollo y de tests **DEBEN inspeccionar** el catálogo [`dotnet/skills`](https://github.com/dotnet/skills), que contiene skills, plugins y otros artefactos. Deben identificar el mínimo conjunto pertinente a esa tarea por categoría —desarrollo .NET, tests, web, datos u otra— y **cargar y usar solo esos recursos**.
- **NO DEBEN** instalar ni cargar todo el catálogo, ni usar skills, plugins u otros artefactos no relacionados con la tarea. Solo si `dotnet/skills` no incluye un recurso pertinente o no cubre el paso requerido, el agente **PUEDE** recurrir al flujo genérico y **DEBE** indicarlo brevemente en la issue, entrega o handoff, con el motivo. Usar un recurso especializado no sustituye compilar, probar, revisar el diff ni cumplir la especificación.

## ADR

- Toda decisión con alternativas reales se registra con la plantilla `docs/adr/0000-plantilla.md` y el siguiente número libre.
- Un ADR aceptado no se edita salvo para corregir la redacción o marcar su sustitución.
- Para cambiar una decisión, crea un ADR sucesor con `Sustituye a: ADR-NNNN`; no reescribas la decisión antigua para ocultar el cambio.
- Actualiza siempre `docs/adr/README.md`.
- ADR-0123 admite GitHub y Gitea como proveedores de repositorios de contenido. ADR-0116 sigue vigente en lo demás: conserva las decisiones mecánicas de sincronización, credenciales, LFS y copias, sustituyendo las partes específicas de Gitea de los ADR 0007, 0010, 0074, 0099 y 0108.

## Convenciones normativas

- Los niveles normativos van en mayúsculas y negrita: **DEBE**, **NO DEBE**, **DEBERÍA**, **NO DEBERÍA**, **PUEDE**. En minúscula no son normativos.
- Identificadores `<ÁREA>-<NNN>`. Un ID nunca se reutiliza; si se elimina, se marca `Obsoleto`.
- Mantén el castellano técnico, la numeración, la trazabilidad y las matrices al modificar requisitos.
- Usa las plantillas de `.github/ISSUE_TEMPLATE/` y mantiene una sola issue activa por agente.
