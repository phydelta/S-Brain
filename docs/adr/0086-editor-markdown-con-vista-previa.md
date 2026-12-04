# ADR-0086 — Las páginas se editan en un editor de texto markdown con vista previa; sin WYSIWYG en v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-032, UI-033 |

## Contexto
La web escribe (ADR-0002) y ALC-007 deja a Gitea \#20 (histórico) el tipo de editor. El borrador (§8) tenía la edición en la UI como no-objetivo. El contenido debe poder editarse fuera del sistema (ALC-012) y ser compatible en parte con Obsidian (LNK-019). Tiene sintaxis propia: wikilinks, embeds, citas Pandoc y bloques Mermaid (§6.4, §6.6). Los diagramas ya tienen vista previa en vivo (ADR-0031). El propietario prefiere un editor de markdown con vista previa.

## Opciones consideradas
1. **Editor de texto markdown** con resaltado, autocompletado y vista previa renderizada al lado.
2. **WYSIWYG**: se edita sobre el texto ya formateado.
3. **Ambos**, conmutables.

## Criterios de evaluación

| Criterio | 1. Markdown | 2. WYSIWYG | 3. Ambos |
|---|---|---|---|
| El fichero queda como se escribe | Sí | No: el editor reescribe el markdown | Solo en modo texto |
| Wikilinks, citas y Mermaid | Texto normal, con autocompletado | Exige extensiones a medida | Las dos cosas |
| Diferencias limpias en git | Sí | Cambios de formato no pedidos | Según el modo |
| Coste | Bajo | Alto | El más alto |
| Comodidad para texto largo | Buena con vista previa | La mejor | La mejor |

## Decisión
Se adopta la **opción 1**. El cuerpo de una página se edita como **texto markdown** en un editor con resaltado de sintaxis, autocompletado de enlaces y citas, y una **vista previa** al lado que se actualiza mientras se escribe, con el mismo render que la vista de la página. El sistema guarda el cuerpo tal como se escribe. El editor puede ser una librería de terceros integrada por interop (DEP-005). El WYSIWYG queda fuera de v1.

## Consecuencias
- **Positivas:** fidelidad total al formato, diferencias de git limpias y misma experiencia que en un editor externo.
- **Negativas / costes asumidos:** hay que conocer markdown. La vista previa ocupa media pantalla, y por eso la edición se diseña para escritorio (ADR-0090).
- **Impacto en otras secciones o issues:** ALC-007 (nota resuelta), §1.2.3 (el WYSIWYG pasa a «fuera de v1»), DEP-005 (librería del editor), SEC-038 (CSP compatible con el editor).
