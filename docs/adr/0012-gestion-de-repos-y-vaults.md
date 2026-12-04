# ADR-0012 — Gestión de repositorios y vaults en v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#2 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-017, ALC-018, ALC-019 |

## Contexto
La issue Gitea \#2 (histórico) incluye como casos de uso "añadir vault", "añadir repositorio" y "mover vault a otro repo". El borrador (§11.3) ya describía mover un vault como un procedimiento con `git filter-repo` y un cambio de configuración, sin cambios de código.

## Opciones consideradas
1. **Añadir vault como función; añadir repo y mover vault como procedimientos**: crear un vault (estructura vacía y configuración) lo hace el sistema. Añadir un repositorio es un cambio de configuración. Mover un vault es un procedimiento manual documentado.
2. **Las tres como funciones del sistema.**
3. **Las tres como procedimientos de operación.**

## Criterios de evaluación

| Criterio | 1 | 2 | 3 |
|---|---|---|---|
| Frecuencia esperada | Vault: a menudo. Repo y mover: raro | — | — |
| Riesgo de la operación | Mover reescribe historial: es delicado | Igual, pero automatizado | Igual |
| Coste de implementación | Bajo | Alto | Nulo |

## Decisión
- **Añadir un vault** es un caso de uso del sistema en v1.
- **Añadir un repositorio** es un procedimiento de configuración: **no requiere cambios de código**.
- **Mover un vault a otro repositorio** es un procedimiento manual documentado (Gitea \#22 (histórico)): **no requiere cambios de código** y no es una función del sistema en v1.

## Consecuencias
- **Positivas:** la operación frecuente es cómoda y las delicadas quedan bajo control manual y explícito.
- **Negativas / costes asumidos:** mover un vault exige seguir a mano un procedimiento que reescribe historial.
- **Impacto en otras secciones o issues:** Gitea \#4 (histórico) (la configuración tiene que permitir añadir repos y reasignar vaults sin tocar código), Gitea \#20 (histórico) (pantalla o acción de crear vault), Gitea \#22 (histórico) (procedimientos documentados).
