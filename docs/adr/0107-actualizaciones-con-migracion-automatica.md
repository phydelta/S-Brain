# ADR-0107 — Al actualizar, el servicio migra su estado solo, tras copiarlo, y no admite volver a una versión anterior sin restaurar la copia

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#22 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DEP-045 a DEP-050 |

## Contexto
Una versión nueva del sistema puede cambiar el esquema de la base del estado (ARQ-009), el formato de los derivados (SRCH-017), la versión de Mermaid (DIAG-014), el contrato (MCP-038) o el esquema del frontmatter (FM-024). Los derivados ya se reconstruyen solos al cambiar su formato (SRCH-020, ARQ-008) y el lint completo se ejecuta al arrancar con una versión nueva (LINT-011). Un cambio del esquema del frontmatter que invalide páginas exige una migración determinista con un commit por repositorio (FM-024). El sistema es mono-usuario y sin alta disponibilidad (ADR-0006): una actualización puede cortar el servicio unos minutos.

## Opciones consideradas
Migración del estado:
1. **Automática al arrancar**, después de una copia del estado.
2. **Orden explícita** que el propietario ejecuta antes de arrancar la versión nueva.

Migración del contenido (FM-024):
- **a.** La lanza el propietario desde la web.
- **b.** Automática al arrancar.

## Criterios de evaluación

| Criterio | 1. Automática | 2. Orden explícita |
|---|---|---|
| Pasos para actualizar | Cambiar la etiqueta de la imagen | Además, ejecutar una orden |
| Riesgo si la migración falla | Ninguno: no arranca y hay copia | Ninguno |
| Volver atrás | Restaurar la copia previa | Restaurar la copia previa |

| Criterio | a. Desde la web | b. Al arrancar |
|---|---|---|
| Commits en los repositorios sin que el propietario lo vea | No | Sí |
| El propietario revisa qué cambia | Sí | No |

## Decisión
Se adoptan la **opción 1** y la **a**. Al arrancar con una versión que necesita migrar el estado, el servicio hace antes una copia (NFR-031) y después migra; si la migración falla, no arranca y deja el estado como estaba. Una versión no arranca con un estado migrado por una versión posterior: volver atrás es restaurar la copia previa a la migración. Las migraciones de contenido de FM-024 se muestran en la web y las lanza el propietario. La versión del sistema sigue `MAYOR.MENOR.PARCHE`.

## Consecuencias
- **Positivas:** actualizar es cambiar la etiqueta de la imagen y reiniciar. Ningún commit de migración llega a los repositorios sin el propietario.
- **Negativas / costes asumidos:** hasta aplicar una migración de contenido, las páginas afectadas aparecen como no válidas. No hay vuelta atrás sin perder lo hecho después de la actualización.
- **Impacto en otras secciones o issues:** FM-024 (quién lanza la migración), NFR-031 (copia antes de migrar), Gitea \#23 (histórico) (roadmap y versiones).
