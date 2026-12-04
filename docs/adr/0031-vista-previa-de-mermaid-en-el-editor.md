# ADR-0031 — Vista previa en vivo de los diagramas Mermaid al editar en la web

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#9 (histórico), Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DIAG-020 |

## Contexto
Con la web de lectura y escritura (ADR-0002), el propietario crea y edita diagramas desde ella (CU-08). Un error de sintaxis Mermaid solo se detectaría al guardar, cuando el sistema rechaza la escritura (ALC-026). El comentario de Gitea \#9 (histórico) pidió valorar un editor con vista previa en vivo, en coordinación con Gitea \#20 (histórico).

La web ya carga mermaid.js, en la versión fijada por ADR-0028, para mostrar los diagramas.

## Opciones consideradas
1. **Vista previa en vivo**: al editar, cada bloque Mermaid se renderiza mientras se escribe.
2. **Sin vista previa en v1**: el error aparece al guardar; el editor se define en Gitea \#20 (histórico).

## Criterios de evaluación

| Criterio | 1. Vista previa | 2. Sin vista previa |
|---|---|---|
| Ciclo de corrección de errores | Inmediato | Un intento de guardado por error |
| Esfuerzo | Bajo: reutiliza la librería de render | Ninguno |
| Coherencia con la validación | La misma versión y configuración que el validador (DEP-008) | — |

## Decisión
La web de v1 **muestra una vista previa en vivo** de cada bloque Mermaid mientras se edita una página, con la misma versión y configuración de Mermaid que el render y el validador. La vista previa muestra el error del parser si el bloque no es válido. No sustituye a la validación al guardar.

## Consecuencias
- **Positivas:** el propietario ve el diagrama y los errores antes de guardar.
- **Negativas / costes asumidos:** más interop JavaScript en el editor (dentro de DEP-005). Renderizar en cada pulsación puede ser costoso con diagramas grandes; el editor puede esperar a que se deje de escribir.
- **Impacto en otras secciones o issues:** Gitea \#20 (histórico) (diseño del editor y modo de renderizado de Blazor).
