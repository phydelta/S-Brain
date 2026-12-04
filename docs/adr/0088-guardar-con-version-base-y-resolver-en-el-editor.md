# ADR-0088 — La web guarda sobre la versión con la que se abrió la página y, si cambió, el propietario lo resuelve en el editor antes de guardar

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-039 a UI-041 |

## Contexto
Mientras el propietario edita una página en la web, un agente o la sincronización pueden cambiarla (CU-08, 3b). ADR-0011 exige detectar los conflictos, no perder ninguna versión y que los resuelva el propietario desde la web. Por MCP, las escrituras llevan la versión base del vault (MCP-013). §11 (Gitea \#17 (histórico)) define cómo se detectan y se guardan los conflictos en general (sincronización, propuestas). En una edición desde la web, el propietario está delante en el momento del choque.

## Opciones consideradas
1. **Versión base y resolución en el editor**: el guardado lleva la versión con la que se abrió la página. Si cambió, no se guarda: el editor muestra la versión base, la actual y la propia, y el propietario las combina allí mismo antes de volver a guardar.
2. **Versión base y conflicto guardado**: si cambió, se guarda como conflicto y el propietario lo resuelve después en la lista de conflictos.
3. **Bloqueo pesimista**: abrir una página para editarla impide que otros la cambien.
4. **Último en guardar gana**.

## Criterios de evaluación

| Criterio | 1. Resolver en el editor | 2. Conflicto guardado | 3. Bloqueo | 4. Último gana |
|---|---|---|---|---|
| Se pierde alguna versión | No | No | No | Sí (contradice ADR-0011) |
| Pasos para el propietario | Uno, en el momento | Dos | Ninguno | Ninguno |
| Bloquea a agentes o a la sincronización | No | No | Sí (incompatible con la edición externa) | No |
| Complejidad | Media | Media | Alta | Baja |

## Decisión
Se adopta la **opción 1**. Cada guardado desde la web lleva la **versión base** de la página. Si la página cambió desde entonces, el sistema **no la sobrescribe**: el editor muestra las diferencias entre la versión base, la actual y la del propietario, sin perder lo escrito, y el propietario elige o combina antes de volver a guardar sobre la versión actual. Además, la web avisa antes de salir con cambios sin guardar y conserva un borrador en el navegador.

## Consecuencias
- **Positivas:** el choque se resuelve cuando el propietario tiene el contexto en la cabeza, y no se acumula como conflicto pendiente.
- **Negativas / costes asumidos:** el editor necesita una vista de tres versiones. El borrador en el navegador deja una copia temporal del texto en el equipo del propietario.
- **Impacto en otras secciones o issues:** §11 (Gitea \#17 (histórico): los conflictos de la sincronización y de las propuestas siguen su propio flujo, CU-11), CU-08.
