# ADR-0096 — El sistema mide las señales de escala con umbrales fijos y las muestra; el propietario decide la palanca

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-019 a NFR-022 |

## Contexto
El borrador (§11) asocia cada eje de crecimiento a una palanca que se aplica «cuando aparece la señal», pero no dice qué se mide ni quién lo mide. Parte de las palancas ya están decididas: la Fase 2 de búsqueda se planifica al cruzar un umbral (ADR-0079, SRCH-027), el grafo tiene un límite de nodos (UI-028) y dividir un vault o moverlo de repositorio es un procedimiento (ADR-0012). El sistema es mono-usuario (ADR-0006): no hay nadie más que vigile la instalación.

## Opciones consideradas
1. **El sistema mide y muestra**: calcula cada señal a diario contra un umbral fijo y la muestra en la web; no aplica ninguna palanca.
2. **El sistema mide y actúa**: además aplica las palancas que pueda aplicar solo (por ejemplo, separar un vault).
3. **Procedimiento manual**: la especificación da los umbrales y el propietario los comprueba cuando quiera.

## Criterios de evaluación

| Criterio | 1. Mide y muestra | 2. Mide y actúa | 3. Manual |
|---|---|---|---|
| El propietario se entera sin buscarlo | Sí | Sí | No |
| Riesgo de cambios estructurales no pedidos | Ninguno | Alto (mover un vault reescribe historia) | Ninguno |
| Coste de implementación | Bajo: datos que el sistema ya tiene | Alto | Nulo |
| Coherencia con ADR-0012 (mover es un procedimiento) | Sí | No | Sí |

## Decisión
Se adopta la **opción 1**. El sistema calcula cada día las señales de la tabla de §13.4 a partir de datos que ya tiene (recuentos, tamaños, duraciones, estadísticas de búsqueda) y las muestra en la página de estado de la web con su valor, su umbral y la palanca recomendada. Una señal superada no bloquea nada ni dispara ningún cambio. Los umbrales son fijos en v1 y salen de los volúmenes objetivo (ADR-0095).

## Consecuencias
- **Positivas:** las señales del borrador quedan medibles y visibles. Ninguna palanca se aplica sin decisión del propietario.
- **Negativas / costes asumidos:** los umbrales no se pueden ajustar por instalación en v1. Hay que guardar un histórico corto de tiempos por operación (NFR-038).
- **Impacto en otras secciones o issues:** §12.6 (umbral de la Fase 2, que se reutiliza), §8.3.5 (página de estado), §6.1.6 (procedimientos de mover un vault), Gitea \#23 (histórico) (roadmap).
