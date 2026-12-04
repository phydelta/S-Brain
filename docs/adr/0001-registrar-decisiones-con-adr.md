# ADR-0001 — Registrar las decisiones con ADR

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#1 (histórico) |
| Sustituye a | — |
| Requisitos derivados | — |

## Contexto
El borrador (§12) acumula decisiones abiertas en una lista de casillas, sin dejar constancia de las alternativas ni del porqué de cada elección. Además, la especificación la van a consumir agentes de desarrollo, que necesitan saber **qué** se decidió y también **por qué**, para no "corregir" decisiones deliberadas.

## Opciones consideradas
1. **Decisiones dentro de la propia especificación**, como notas en cada sección.
2. **ADR**: un fichero por decisión en `docs/adr/`, numerado e inmutable una vez aceptado.
3. **Decisiones solo en las issues de Gitea.**

## Decisión
Opción 2. Cada decisión con alternativas reales se registra como ADR en `docs/adr/`, a partir de [`0000-plantilla.md`](0000-plantilla.md), con el proceso de [`README.md`](README.md). La especificación cita los ADR en el campo *Origen* de sus requisitos.

## Consecuencias
- **Positivas:** historial de decisiones versionado junto a la especificación y legible por agentes; los cambios de decisión quedan explícitos (un ADR sustituye a otro).
- **Negativas:** un fichero más por cada decisión.
- Las issues siguen sirviendo para discutir, pero la decisión vinculante es el ADR.
