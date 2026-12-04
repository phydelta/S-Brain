# ADR-0070 — El estado del servicio va en SQLite, y los derivados de cada vault en su `.kb/`

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#24 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ARQ-007 a ARQ-009 |

## Contexto
El sistema guarda datos que no están en los repositorios de contenido: estado que no se puede recalcular (propuestas, PERM-012; hallazgos semánticos, LINT-027; conflictos, §11; tokens de confirmación, MCP-033; identificadores de petición, MCP-018; commit de referencia del lint semántico, LINT-026) y datos derivados que sí se recalculan (índices de búsqueda, estados computados, texto extraído). VAULT-004 permite guardar los derivados en `.kb/` dentro del clon, y el borrador (§9) proponía SQLite embebido por vault. El sistema es mono-usuario (ADR-0006) y corre en un solo proceso (ADR-0068).

## Opciones consideradas
1. **SQLite en el volumen del servicio**: una base SQLite para el estado del sistema y los derivados de cada vault en su `.kb/` dentro del clon, todo en el volumen de datos del servicio.
2. **PostgreSQL**: un servidor de base de datos para el estado y los índices.

## Criterios de evaluación

| Criterio | 1. SQLite | 2. PostgreSQL |
|---|---|---|
| Piezas que desplegar | Ninguna más | Un servidor de base de datos |
| Concurrencia necesaria (un proceso, un usuario) | Suficiente | Sobrada |
| Copia de seguridad | Copiar el volumen (con la base en un estado coherente) | Volcado de la base más el volumen de los clones |
| Búsqueda vectorial local (DEP-011) | `sqlite-vec` | `pgvector` |
| Borrar y reconstruir los derivados de un vault | Borrar su `.kb/` | Borrar sus tablas |

## Decisión
El servicio guarda en su **volumen de datos**: los clones de los repositorios; los **datos derivados** de cada vault en una carpeta **`.kb/`** de la raíz del vault dentro de su clon (VAULT-004), y el **estado del sistema** en **una base SQLite** fuera de los clones. Los derivados se pueden borrar y reconstruir desde el contenido. El estado del sistema no, y por eso entra en las copias de seguridad.

## Consecuencias
- **Positivas:** ningún servidor más que desplegar. Reconstruir los índices de un vault es borrar su `.kb/`.
- **Negativas / costes asumidos:** la copia de seguridad debe tomar la base SQLite en un estado coherente (por ejemplo, con su API de copia en caliente). Varios procesos escribiendo la misma base no están previstos.
- **Impacto en otras secciones o issues:** §12 (Gitea \#19 (histórico): formato de los índices en `.kb/`), §13 (Gitea \#21 (histórico)) y §14 (Gitea \#22 (histórico): copias de seguridad y volumen de datos).
