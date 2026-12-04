# S-Brain

Repositorio público de especificación y, cuando se apruebe la fase de desarrollo, del producto de conocimiento personal ("second brain") versionado en git.

**Fase actual: análisis.** Solo se trabaja la especificación. No se escribe código del producto ni se configura la factoría multiagente hasta que `docs/especificacion.md` llegue a la versión 1.0.0 (Aprobado).

## Idioma

Todo el trabajo se realiza en castellano: documentación, issues, PR, mensajes de commit, plantillas y respuestas.

## Repositorio y colaboración

- La fuente de verdad es GitHub: `phydelta/S-Brain`, con remoto `origin` en `https://github.com/phydelta/S-Brain.git`.
- Se usan las herramientas de GitHub y `gh` para issues, PR, Projects, milestones y operaciones del repositorio.
- Todo cambio del repositorio nace en una issue cuando el trabajo lo requiera. La numeración y las referencias cruzadas usan `#<número>`.
- Las ramas de especificación siguen `spec/<número-issue>-<tema>` y las PR se dirigen a `main`.
- Solo el propietario revisa, aprueba y fusiona. No fusiones tú.
- Este repositorio es público: nunca añadas secretos, credenciales, datos personales, rutas privadas ni contenido de los vaults del propietario. Antes de publicar, revisa el diff completo.
- No abras una PR ni publiques cambios salvo petición expresa.

## Documentos

- `docs/especificacion.md`: fuente de verdad de los requisitos y decisiones vigentes.
- `docs/arquitectura-knowledge-base.md`: borrador histórico v0.6. Si contradice la especificación o un ADR vigente, no prevalece.
- `docs/adr/`: registro de decisiones, gobernado por `docs/adr/README.md`.
- `docs/flujo-de-colaboracion.md`: Project, labels, milestones y flujo orquestador → desarrollo → tests.

## Proceso de cambio de la especificación

1. Vincular el trabajo con una issue de GitHub, normalmente hija de la meta #1.
2. Trabajar en una rama `spec/<número-issue>-<tema>` cuando se vaya a publicar la propuesta.
3. Actualizar, cuando aplique, la sección afectada, los ADR, el historial de versiones (§0.1), la trazabilidad (Anexo A) y la matriz de requisitos (Anexo B).
4. Validar con búsquedas cruzadas que no queden requisitos, ADR o ejemplos contradictorios.

El documento usa versiones 0.x.y durante el análisis: una versión MENOR por cada sección o decisión consolidada y un PARCHE para cambios de redacción.

## ADR

- Toda decisión con alternativas reales se registra con la plantilla `docs/adr/0000-plantilla.md` y el siguiente número libre.
- Un ADR aceptado no se edita salvo para corregir la redacción o marcar su sustitución.
- Para cambiar una decisión, crea un ADR sucesor con `Sustituye a: ADR-NNNN`; no reescribas la decisión antigua para ocultar el cambio.
- Actualiza siempre `docs/adr/README.md`.
- ADR-0116 define la migración propuesta a GitHub como proveedor de repositorios de contenido en v1. Conserva las decisiones mecánicas de sincronización, credenciales, LFS y copias, sustituyendo las partes específicas de Gitea de los ADR 0007, 0010, 0074, 0099 y 0108.

## Convenciones normativas

- Los niveles normativos van en mayúsculas y negrita: **DEBE**, **NO DEBE**, **DEBERÍA**, **NO DEBERÍA**, **PUEDE**. En minúscula no son normativos.
- Identificadores `<ÁREA>-<NNN>`. Un ID nunca se reutiliza; si se elimina, se marca `Obsoleto`.
- Mantén el castellano técnico, la numeración, la trazabilidad y las matrices al modificar requisitos.
- Usa las plantillas de `.github/ISSUE_TEMPLATE/` y mantiene una sola issue activa por agente.
