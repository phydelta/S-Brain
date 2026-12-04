# ADR-0064 — Las propuestas pendientes se guardan en un almacén del sistema, fuera de git

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#16 (histórico) |
| Sustituye a | — |
| Requisitos derivados | PERM-012 a PERM-015 |

## Contexto
El borrador (§10) describe la propuesta como un cambio «no confirmado, sin push». Con varios clones, una propuesta local no la vería nadie. La issue Gitea \#16 (histórico) plantea tres opciones: rama y PR en Gitea, carpeta `proposals/` o un almacén fuera de git. El propietario aclaró en Gitea \#16 (histórico) que la revisión se hace desde la web (ALC-039, ALC-040) y que las propuestas pueden vivir en el sistema. ADR-0044 ya guarda los hallazgos semánticos en un almacén del sistema, y ALC-016 pide no atarse a Gitea.

## Opciones consideradas
1. **Almacén del sistema**: cada propuesta se guarda, con su petición completa, en un almacén del sistema fuera de los repositorios de contenido. Al aprobarla, se confirma un commit normal.
2. **Ramas en el repositorio**: cada propuesta es una rama `proposals/<id>` publicada en Gitea.
3. **Pull requests de Gitea**: rama y PR, y se aprueba fusionando.
4. **Carpeta `proposals/` en el vault**: la propuesta se versiona como ficheros dentro del vault.

## Criterios de evaluación

| Criterio | 1. Almacén | 2. Ramas | 3. PR de Gitea | 4. Carpeta |
|---|---|---|---|---|
| Revisión en la web (ALC-039, ALC-040) | Sí | Sí | No, en Gitea | Sí |
| Independencia de Gitea (ALC-016) | Total | Parcial | Ninguna | Total |
| Ruido en el repositorio y en el remoto | Ninguno | Una rama por propuesta | Rama y PR | Ficheros que no son contenido |
| Conserva la operación (ingest, archivado, borrado) y no solo ficheros | Sí | Solo ficheros | Solo ficheros | Solo ficheros |
| Visible sin el sistema | No | Sí | Sí | Sí |
| Copias de seguridad | Hay que incluir el almacén | Las de git | Las de Gitea | Las de git |

## Decisión
Las propuestas se guardan en un **almacén del sistema**, fuera de los repositorios de contenido. Cada propuesta conserva la petición completa de la operación (incluidos los ficheros binarios), su versión base y su estado. Las propuestas no son contenido: no aparecen en búsquedas, lint, índices ni estados calculados hasta que se aprueban. Al aprobarse, el sistema ejecuta la operación y la confirma en un commit normal.

## Consecuencias
- **Positivas:** el repositorio solo contiene contenido aprobado. La aprobación reproduce la operación original, con su entrada de `log.md` y su mensaje de commit.
- **Negativas / costes asumidos:** las propuestas pendientes no se ven sin el sistema, y el almacén tiene que entrar en las copias de seguridad.
- **Impacto en otras secciones o issues:** Gitea \#24 (histórico) (dónde vive el almacén, junto al de hallazgos), §13 (Gitea \#21 (histórico)) y §14 (Gitea \#22 (histórico): copias de seguridad).
