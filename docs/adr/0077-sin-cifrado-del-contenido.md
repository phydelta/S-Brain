# ADR-0077 — El sistema no cifra el contenido; la confidencialidad en reposo es del almacenamiento

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-041, SEC-042 |

## Contexto
El vault `personal` puede guardar datos personales o sensibles. La issue Gitea \#18 (histórico) pregunta si hace falta cifrado en reposo o excluir ficheros. El contenido debe poder usarse sin el sistema (ALC-012), en texto plano (ALC-028), y el sistema busca, valida y renderiza ese contenido. Los datos están en el servidor (clones, `.kb/`, SQLite), en Gitea y en las copias.

## Opciones consideradas
1. **Sin cifrado propio**: la confidencialidad en reposo la da el almacenamiento (cifrado de disco del servidor, de Gitea y de las copias).
2. **Cifrado de ficheros en el repositorio** (git-crypt, age o similar) para todo un vault o para algunos ficheros.
3. **Excluir ficheros sensibles**: un patrón de ficheros que el sistema no publica en el remoto.

## Criterios de evaluación

| Criterio | 1. Almacenamiento | 2. Cifrado en el repo | 3. Excluir |
|---|---|---|---|
| Contenido usable sin el sistema (ALC-012, ALC-028) | Sí | No sin la clave | Sí, pero solo en el servidor |
| Búsqueda, enlaces, lint y diffs | Sí | Solo descifrando en el servidor | Sí |
| Protege si roban el disco o una copia | Si el almacenamiento está cifrado | Sí | No |
| Protege si se filtra el acceso a Gitea | No | Sí | Parcialmente |
| Gestión de claves | Del sistema operativo | Una clave que no se puede perder | Ninguna |

## Decisión
Se adopta la **opción 1**. El sistema **no cifra** el contenido de los repositorios ni excluye ficheros de la publicación. La confidencialidad en reposo **debería** darla el cifrado del almacenamiento del servidor, de Gitea y de las copias de seguridad (§14). Como medida complementaria, los registros técnicos del servicio no incluyen contenido de páginas ni de fuentes.

## Consecuencias
- **Positivas:** el contenido sigue siendo markdown legible con cualquier editor, y la búsqueda y el lint funcionan sin claves.
- **Negativas / costes asumidos:** quien obtenga acceso a Gitea o a una copia sin cifrar lee todo. Un secreto escrito en una página queda en el historial, porque no hay purga (ADR-0027).
- **Impacto en otras secciones o issues:** §13 y §14 (Gitea \#21 (histórico), Gitea \#22 (histórico): cifrado de disco y de las copias como recomendación de despliegue).

## Notas
Cifrar un vault concreto podría reconsiderarse con un ADR nuevo si aparece un caso que lo justifique; exigiría decidir qué se indexa y cómo se edita fuera del sistema.
