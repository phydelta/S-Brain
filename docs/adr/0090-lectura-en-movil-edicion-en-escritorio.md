# ADR-0090 — Las vistas de lectura se adaptan al móvil; la edición se diseña para escritorio

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-005, UI-006 |

## Contexto
La issue Gitea \#20 (histórico) pregunta por móvil y diseño adaptable. El propietario accede también por VPN (ADR-0004), y por tanto desde el móvil. El editor tiene vista previa al lado (ADR-0086), y la resolución de cambios concurrentes muestra varias versiones (ADR-0088). El propietario quiere **leer en el móvil y editar en el escritorio**.

## Opciones consideradas
1. **Lectura adaptable y edición de escritorio**: leer, buscar, ver el log y revisar propuestas funcionan en el móvil; las vistas de edición se diseñan para escritorio, sin bloquearlas en pantallas pequeñas.
2. **Todo adaptable**, edición incluida.
3. **Solo escritorio**.

## Criterios de evaluación

| Criterio | 1. Lectura adaptable | 2. Todo | 3. Escritorio |
|---|---|---|---|
| Uso real previsto | Encaja | Más de lo necesario | Pierde la lectura en el móvil |
| Coste de diseño y pruebas | Medio | Alto | Bajo |

## Decisión
Se adopta la **opción 1**. Las vistas de lectura (página, catálogo, búsqueda, cronología, fuentes, hallazgos, propuestas) **se usan desde 360 px de ancho** sin desplazamiento horizontal de la página. Las vistas de edición y de resolución se diseñan para **1 024 px o más**; en pantallas menores siguen disponibles, aunque sean menos cómodas.

## Consecuencias
- **Positivas:** se cubre el uso real con un esfuerzo contenido.
- **Negativas / costes asumidos:** editar desde el móvil será incómodo.
- **Impacto en otras secciones o issues:** §13 (Gitea \#21 (histórico): pruebas en móvil).
