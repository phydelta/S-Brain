# ADR-0020 — Fechas y estado de revisión de una página se calculan de git

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#6 (histórico) |
| Sustituye a | — |
| Requisitos derivados | FM-019, FM-020, FM-021 |

## Contexto
El frontmatter del borrador (§5) incluye `created` y `updated`, y la issue Gitea \#6 (histórico) propone otros campos candidatos: `author` (humano o agente) y `status` (borrador o verificado), este último por el principio de "desconfianza del output del modelo" (borrador §2).

Todos ellos describen el **historial** de la página, no su contenido, y git ya guarda ese historial: quién cambió el fichero, cuándo, y si fue el propietario o un agente (ALC-027). ALC-025 prohíbe guardar como dato editable un estado que se pueda calcular a partir de los repositorios.

## Opciones consideradas
**Fechas (`created`, `updated`):**
1. **Calculadas de git**: no están en el frontmatter.
2. **En el frontmatter, mantenidas por el sistema**: el sistema las sobrescribe en cada escritura.
3. **En el frontmatter, escritas por quien edita**: el sistema solo valida el formato.

**Estado de revisión:**
1. **Calculado de git**: una página cuyo último cambio de contenido es de un agente figura como "no revisada" hasta que el propietario la edita o la marca como revisada desde la web, lo que queda registrado en git.
2. **Campo `status` controlado**: `draft | verified`; solo el propietario pone `verified` y cualquier escritura de un agente lo devuelve a `draft`.
3. **Fuera de v1**: no se distingue el contenido revisado.

## Criterios de evaluación

| Criterio | Calculado de git | En frontmatter, por el sistema | En frontmatter, por quien edita |
|---|---|---|---|
| Coherencia con ALC-025 | Total | Baja | Baja |
| Se desajusta con edición externa | No | Sí, hasta la siguiente escritura | Sí |
| Visible sin el sistema | Con `git log` | En el fichero | En el fichero |
| Nota antigua importada | Fecha de importación | Fecha de importación | Fecha real, si se escribe |

| Criterio | Revisión calculada | Campo `status` | Fuera de v1 |
|---|---|---|---|
| Falseable editando el fichero | No | Sí, por edición externa | — |
| Distingue lo escrito por agentes y no revisado | Sí | Sí | No |
| Coste | Cálculo sobre el historial y una acción "marcar como revisada" | Regla de escritura | Nulo |

## Decisión
- La fecha de creación y la de última modificación de una página **se calculan del historial de git** y no están en el frontmatter.
- **No hay campo `status`.** El sistema calcula si una página está **revisada**: no lo está si su último cambio de contenido lo hizo un agente y después no hay una revisión del propietario. El propietario revisa una página editándola o marcándola como revisada desde la web, y la marca queda registrada en el historial de git.
- Tampoco hay campo `author`: la autoría se obtiene de git (ALC-027).

## Consecuencias
- **Positivas:** el frontmatter solo describe el contenido y no hay metadatos que se desajusten. El estado "no revisada" no se puede falsear editando un campo.
- **Negativas / costes asumidos:**
  - Calcular estas fechas y estados exige recorrer el historial de git. Se puede cachear como cualquier dato derivado (VAULT-004).
  - Una nota antigua importada figura con la fecha de importación. Si importa la fecha original, se puede guardar en `extra` (ADR-0022) o en el texto.
  - Reescribir el historial (squash, rebase) altera las fechas calculadas. Mover un vault con `git filter-repo --path` (§6.1.6) sí las conserva.
- **Impacto en otras secciones o issues:** Gitea \#17 (histórico) (formato del commit que registra una revisión sin cambiar el contenido, y de la autoría de ALC-027), Gitea \#19 (histórico) (caché de los valores calculados), Gitea \#20 (histórico) (mostrar fechas y estado de revisión, acción "marcar como revisada"), Gitea \#13 (histórico) (el lint puede listar las páginas no revisadas).
