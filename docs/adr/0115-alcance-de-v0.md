# ADR-0115 — v0 recorre el ciclo completo de la wiki con los formatos definitivos; propuestas, renombrar, borrar, retirar, lint semántico, revisión y objetivos de rendimiento quedan para v1

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#23 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-047, ALC-049, ALC-052; versión de los requisitos (Anexo B) |

## Contexto
ADR-0114 crea una versión v0 incluida en v1. Falta decidir qué requisitos entran en ella. El propietario la quiere usable con un vault real: núcleo, API, MCP y web de lectura y edición básica. Hay dos fuerzas en juego:
- **Lo que se escribe en v0 es contenido real** que tiene que seguir valiendo en v1. Si cambiara el formato del frontmatter, de los enlaces, de `index.md`, de `log.md` o de los mensajes de commit, habría que migrar el contenido (FM-024).
- **Los datos solo están a salvo si se publican en Gitea.** Sin sincronización, conflictos, autenticación y copias del estado, v0 no se podría usar con contenido real.

El borrador (§13) dejaba los diagramas fuera de v0 y preguntaba cómo se supervisa el ingest sin propuestas (Gitea \#23 (histórico)).

## Opciones consideradas
1. **Ciclo completo con formatos definitivos**: v0 contiene todos los formatos, la validación, la sincronización, los conflictos, la seguridad y el flujo registrar → ingest → consultar → archivar, por MCP y por la web. Quedan para v1 las funciones que no cambian ningún formato ni ponen en riesgo los datos.
2. **v0 sin web**: núcleo, API y MCP; la web llega en v1.
3. **v0 de solo lectura**: web y MCP de lectura sobre contenido escrito a mano, como el borrador.

## Criterios de evaluación

| Criterio | 1. Ciclo completo | 2. Sin web | 3. Solo lectura |
|---|---|---|---|
| Usable con contenido real | Sí | Solo desde Claude Code | No: no hay ingest |
| Riesgo de migrar el contenido al pasar a v1 | Ninguno | Ninguno | Alto: los formatos no se ejercitan |
| Prueba pronto las partes de más riesgo (sincronización, conflictos, validador de Mermaid, extracción de texto) | Sí | En parte | No |
| Tamaño | ~80 % de los requisitos | Menor | Mucho menor |

## Decisión
Se adopta la **opción 1**. v0 contiene todos los requisitos salvo estos, que quedan en v1:
- **Propuestas y política de escritura** (ALC-038 a ALC-040, PERM-005 a PERM-025, ING-031, QRY-021, MCP-022, MCP-031, UI-051, UI-052, SYNC-033, SYNC-041). En v0, toda escritura de un agente se confirma directamente. El ingest se supervisa en la sesión de Claude Code (ING-022, ADR-0036), así que las propuestas no hacen falta para supervisarlo.
- **Renombrar, borrar y retirar** (VAULT-018, VAULT-019, BIN-014, LNK-018, IDX-022 a IDX-024, MCP-032, MCP-033, UI-043, UI-044, UI-048). En v0 se hacen por edición externa (ALC-012).
- **Lint semántico, excepciones y panel de lint** (LINT-002, LINT-017 a LINT-035, MCP-029, MCP-030, UI-050).
- **Revisión de páginas** (FM-021, UI-021, UI-022, SYNC-043, SYNC-045).
- **Vistas y comodidades de la web**: móvil, inglés, accesibilidad, teclado, vistas por tipo, historial y restaurar, grafo, previsualización de fuentes, autocompletado, borrador en el navegador, imágenes desde el editor, reglas del vault, configuración, cronología del log y vista previa en vivo, zoom y exportación de diagramas.
- **Objetivos de rendimiento, coste y escala, y su medida** (NFR-001 a NFR-022, NFR-042, NFR-050, SRCH-021, SRCH-024 a SRCH-027).
- **Otros**: re-ingest (ING-037, ING-038), proxy inverso y aviso de caducidad del certificado (DEP-031, DEP-032), migraciones de contenido (DEP-048), rotación de secretos sin reiniciar (SEC-029), eventos de seguridad en la web (SEC-045), catálogo y versión 1.0 del contrato MCP (MCP-019, MCP-036, MCP-038).

Los diagramas Mermaid, con su validación y su render, están en v0. Así las reglas comunes y `schema/AGENTS.md` de v0 ya los contemplan.

## Consecuencias
- **Positivas:** el contenido creado con v0 vale para v1 sin migración (ALC-047). Las partes de más riesgo se prueban en v0.
- **Negativas / costes asumidos:** v0 es grande, alrededor del 80 % de los requisitos. Sin propuestas, el propietario no puede imponer revisión previa a las escrituras de un agente: revisa en la sesión de Claude Code y en el historial de git. Sin renombrar ni borrar en el sistema, esas operaciones pasan por la edición externa.
- **Impacto en otras secciones o issues:** columna Versión de todas las secciones y del Anexo B; contrato MCP de v0 (ALC-049).
