# ADR-0011 — Los conflictos de escritura los resuelve el propietario desde la web

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#2 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-041, ALC-042, ALC-043 |

## Contexto
El borrador (§4.4) evitaba los conflictos porque "solo el MCP escribe". El ADR-0002 (web de lectura y escritura) invalida esa premisa: el propietario desde la web, Claude Code vía MCP y cualquier cambio hecho directamente en Gitea pueden modificar la misma página a la vez. El comentario del propietario en Gitea \#2 (histórico) pide el caso de uso "resolver conflicto web ↔ agente".

## Opciones consideradas
1. **Resolución humana**: el sistema detecta el conflicto, no pierde ninguna de las versiones y el propietario elige o combina desde la web.
2. **Evitación**: el sistema impide el conflicto (bloqueo o rechazo del segundo cambio) y quien llega tarde reintenta. No hay caso de uso de resolución.

## Criterios de evaluación

| Criterio | 1. Resolución humana | 2. Evitación |
|---|---|---|
| Riesgo de perder trabajo | Nulo | Bajo, si quien reintenta es un humano a mitad de edición |
| Cubre cambios hechos fuera del sistema (Gitea, editor) | Sí | No: el bloqueo no alcanza a git |
| Coste de implementación | Mayor (pantalla de resolución) | Menor |

## Decisión
Cuando dos cambios concurrentes afectan a la misma página, el sistema **detecta** el conflicto, **no pierde** ninguna de las versiones y el **propietario lo resuelve desde la web**, eligiendo una versión o combinándolas. La mecánica concreta (detección, granularidad, combinación automática cuando no hay solape) se decide en Gitea \#17 (histórico).

## Consecuencias
- **Positivas:** ningún cambio se pierde en silencio, venga de donde venga.
- **Negativas / costes asumidos:** hay que construir una vista de resolución en la web (Gitea \#20 (histórico)). Un conflicto puede dejar una página bloqueada o pendiente hasta que el propietario intervenga.
- **Impacto en otras secciones o issues:** Gitea \#17 (histórico), Gitea \#20 (histórico), Gitea \#24 (histórico). Nada impide que Gitea \#17 (histórico) añada medidas para *reducir* conflictos, siempre que no sustituyan a la resolución.
