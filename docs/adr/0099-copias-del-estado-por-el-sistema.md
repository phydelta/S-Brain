# ADR-0099 — El contenido se protege con las copias de Gitea; el sistema copia cada día la base del estado

| Campo | Valor |
|---|---|
| Estado | Sustituida por ADR-0116 |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-030 a NFR-035 |

## Contexto
El remoto de Gitea es la fuente de verdad del contenido (ALC-035): cada clon del servicio se puede volver a obtener de él, y `.kb/` se reconstruye (ARQ-008). Lo que no se puede recalcular está en la base SQLite del estado (ARQ-009): propuestas, hallazgos semánticos, conflictos, hashes de la contraseña y de los tokens, eventos de seguridad. Los objetos LFS de `raw/` viven en el almacenamiento LFS de Gitea (BIN-010). Gitea es del propietario (ADR-0007) y su copia no la gestiona este sistema.

## Opciones consideradas
1. **Gitea fuera + estado por el sistema**: el propietario copia Gitea, con su almacenamiento LFS, fuera del sistema; el sistema hace cada día una copia consistente de la base del estado y conserva las últimas.
2. **Todo externo**: el sistema solo garantiza que el volumen se puede copiar en caliente y documenta el procedimiento.
3. **Copia completa por el sistema**: el estado y los clones, con sus objetos LFS, a un destino externo.

## Criterios de evaluación

| Criterio | 1. Gitea + estado | 2. Todo externo | 3. Completa |
|---|---|---|---|
| Copia de SQLite consistente sin parar el servicio | Sí, la hace el sistema | Depende de la herramienta externa | Sí |
| Duplica lo que ya está en Gitea | No | No | Sí |
| El propietario sabe si la última copia funcionó | Sí | No | Sí |
| Coste de implementación | Bajo | Nulo | Alto |

## Decisión
Se adopta la **opción 1**. El sistema copia la base del estado cada día, en caliente y de forma consistente, a un directorio de copias configurado en la instalación; comprueba cada copia y conserva las 14 últimas por defecto. La copia de Gitea, incluido su almacenamiento LFS, es un requisito previo del despliegue y responsabilidad del propietario. Objetivos: del contenido se pierde como mucho lo no publicado en Gitea; del estado, como mucho 24 horas (RPO); y la instalación se recupera en menos de 4 horas desde que hay servidor y Gitea disponibles (RTO).

## Consecuencias
- **Positivas:** el estado que no se puede recalcular tiene copia sin depender de herramientas externas, y el propietario ve en la web si la última copia funcionó.
- **Negativas / costes asumidos:** las copias contienen las propuestas (con su contenido) y los hashes de la contraseña y de los tokens: el directorio de copias se protege como el volumen de datos (ADR-0077). Los commits no publicados en Gitea se pierden si se pierde el volumen.
- **Impacto en otras secciones o issues:** ARQ-007 y ARQ-009 (copias), UI-003 (aviso de copia fallida), §14 (Gitea \#22 (histórico): directorio de copias, procedimiento de restauración y copia de Gitea como requisito previo).
