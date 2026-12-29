# ADR-0125 — La página de entrada de un vault se declara en `vault.yaml`

| Campo | Valor |
|---|---|
| Estado | Propuesta |
| Fecha | 2026-12-29 |
| Decisor | phydelta |
| Issue | #96 |
| Sustituye a | — |
| Requisitos derivados | REPO-023, REPO-024, LINT-036, UI-072 |

## Contexto

La portada del rediseño (ADR-0124) destaca una página por la que empezar a leer el vault. El sistema necesita saber cuál es. Las reglas de un vault que aplica el sistema van en `vault.yaml` (ADR-0032, SCH-014).

## Opciones consideradas

1. **Clave opcional `home` en `vault.yaml`**, con el slug de la página.
2. **Convención de nombre**, por ejemplo una página con slug `inicio` o `home`.
3. **Clave en el frontmatter** de la propia página.
4. **Cálculo**: la página con más enlaces entrantes.

## Criterios de evaluación

| Criterio | 1. `vault.yaml` | 2. Convención | 3. Frontmatter | 4. Cálculo |
|---|---|---|---|---|
| Explícita | Sí | No | Sí | No |
| Una sola por vault, por construcción | Sí | Sí | No | Sí |
| No reserva nombres ni depende del idioma | Sí | No | Sí | Sí |
| Estable aunque cambien los enlaces | Sí | Sí | Sí | No |
| Sigue a la página si se renombra | Hay que actualizarla | No | Sí | Sí |

## Decisión

Se adopta la **opción 1**: una clave opcional `home` en `vault.yaml` con el slug de una página del vault. Si no está, la portada no destaca ninguna. Al renombrar la página, el sistema actualiza la clave en el mismo commit. Si la página no existe, el vault sigue siendo válido y el lint lo avisa.

## Consecuencias

- **Positivas:** la elección es del propietario, queda en git y no cambia sola.
- **Negativas / costes asumidos:** el renombrado tiene que tocar `vault.yaml`. Un servicio anterior rechaza la clave, porque el esquema es cerrado (REPO-018): no se puede añadir hasta que toda la instalación la admita, ni volver después a una versión anterior sin quitarla.
- **Impacto en otras secciones o issues:** §6.1.3, §7.3, §8.3.7 y Anexo B. El renombrado que pide un agente actualiza `home` como efecto de la operación del sistema; el agente sigue sin poder escribir en `vault.yaml` (SCH-016, PERM-004).
