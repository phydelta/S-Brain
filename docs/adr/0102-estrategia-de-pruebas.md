# ADR-0102 — Pruebas automatizadas por requisito, con vaults de ejemplo versionados y pruebas de rendimiento y de restauración

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-045 a NFR-051 |

## Contexto
Cada requisito tiene un método de verificación (§2.4) y muchos son `Test`. Los validadores (frontmatter, enlaces, Mermaid, `log.md`) son la pieza que más se reutiliza: la web y el MCP aplican los mismos (ALC-026, ARQ-003). Ya se exige un conjunto de consultas de prueba sobre dos vaults (SRCH-024). Los tiempos de §13.2 y los presupuestos de §13.3 solo se pueden comprobar con vaults del tamaño objetivo. Una copia solo sirve si se puede restaurar.

## Opciones consideradas
1. **Pruebas por requisito**: cada requisito `Test` tiene al menos una prueba automatizada que lo cita; vaults de ejemplo versionados como fixture; pruebas de contrato, de rendimiento y de restauración antes de cada versión.
2. **Cobertura de código** como criterio (por ejemplo, un porcentaje mínimo).
3. **Sin estrategia exigida**: la decide el desarrollo.

## Criterios de evaluación

| Criterio | 1. Por requisito | 2. Cobertura | 3. Ninguna |
|---|---|---|---|
| Trazabilidad requisito → prueba | Sí | No | No |
| Verifica los no funcionales | Sí | No | No |
| Coste | Moderado | Moderado | Nulo al principio |

## Decisión
Se adopta la **opción 1**. Las pruebas se versionan con el código, se ejecutan con una sola orden y sin acceso a internet, y citan los identificadores de los requisitos que verifican. Hay dos vaults de ejemplo versionados (en castellano y en inglés, los de SRCH-024) que cubren todos los tipos de página, diagramas, fuentes en LFS y enlaces entre vaults, y un vault con errores intencionados para el lint. Antes de cada versión se ejecutan las pruebas de rendimiento sobre vaults sintéticos del tamaño objetivo y una prueba de restauración.

## Consecuencias
- **Positivas:** la matriz de requisitos (Anexo B) se puede contrastar con las pruebas. Los validadores tienen casos válidos e inválidos compartidos.
- **Negativas / costes asumidos:** generar vaults sintéticos y mantener los de ejemplo tiene coste. Las pruebas que necesitan Gitea usan un Gitea local de pruebas.
- **Impacto en otras secciones o issues:** §12.5 (SRCH-024), §14 (Gitea \#22 (histórico): entorno de pruebas), Gitea \#23 (histórico) (criterios de aceptación por versión).
