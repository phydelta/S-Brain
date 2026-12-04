# ADR-0010 — Procesos automáticos en v1

| Campo | Valor |
|---|---|
| Estado | Sustituida por ADR-0116 |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#2 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-033, ALC-034, ALC-035, ALC-036, ALC-037 |

## Contexto
La issue Gitea \#2 (histórico) incluye "procesos automáticos (lint programado, sync)" entre los actores. Por el ADR-0005 el sistema no invoca ningún LLM, así que un proceso automático solo puede hacer operaciones deterministas. Esta decisión fija **qué** se ejecuta sin intervención. **Dónde** corre cada proceso depende de la arquitectura de componentes (Gitea \#24 (histórico)) y aquí queda abierto a propósito.

## Opciones consideradas
Cada proceso puede ser automático en v1 o quedar para más adelante:
1. **Lint determinista periódico**: frontmatter, enlaces rotos, huérfanos, sintaxis de diagramas, LFS y fuentes sin ingerir.
2. **Sincronización con Gitea**: en los dos sentidos.
3. **Reindexado de la búsqueda** tras cada cambio.
4. **Nada automático en v1**: todo lo lanza el humano o Claude Code.

## Criterios de evaluación

| Criterio | Automático | Manual |
|---|---|---|
| Frescura de lo que ve el propietario en la web | Alta | Depende de que se acuerde de lanzarlo |
| Detección temprana de problemas (lint) | Sí | No |
| Complejidad (planificación, fallos en segundo plano) | Mayor | Menor |

## Decisión
En v1 son **automáticos** los tres procesos: el **lint determinista periódico**, la **sincronización con Gitea** en los dos sentidos y el **reindexado de la búsqueda** tras cada cambio. Ningún proceso automático invoca un LLM (ADR-0005).

## Consecuencias
- **Positivas:** la web refleja el estado real del contenido sin acciones manuales. Los problemas de formato se detectan sin abrir Claude Code.
- **Negativas / costes asumidos:** hacen falta planificación, registro de ejecución y gestión de fallos de procesos en segundo plano.
- **Impacto en otras secciones o issues:** Gitea \#13 (histórico) (separación entre lint determinista y semántico, y periodicidad), Gitea \#17 (histórico) (mecánica y frecuencia de la sincronización), Gitea \#19 (histórico) (reindexado incremental), Gitea \#21 (histórico) (latencias aceptables), Gitea \#24 (histórico) (componente que ejecuta cada proceso).
