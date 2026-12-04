# ADR-0032 — Las reglas que aplica el sistema van en `vault.yaml`; `AGENTS.md` es solo prosa

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#10 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SCH-001, SCH-002, SCH-014, SCH-015, SCH-018 |

## Contexto
El borrador (§10) sugería que el schema de cada vault configurase también qué puede hacer un agente, por ejemplo qué tipos de página exigen propuesta en lugar de escritura directa. Esa política se define en §9 (Gitea \#16 (histórico)), pero Gitea \#10 (histórico) tiene que decidir dónde se declara.

`schema/AGENTS.md` es texto para un LLM. Una regla que el sistema aplica de forma determinista necesita un formato con esquema y validación. Cada vault ya tiene `vault.yaml` (ADR-0014), con un esquema JSON que el sistema valida (REPO-018) y que admite ampliaciones (nota de REPO-018).

## Opciones consideradas
1. **En `vault.yaml`**, ampliando su esquema. `AGENTS.md` es solo prosa.
2. **Un bloque YAML dentro de `AGENTS.md`**.
3. **Un fichero aparte**, por ejemplo `schema/policy.yaml`.

## Criterios de evaluación

| Criterio | 1. `vault.yaml` | 2. Bloque en `AGENTS.md` | 3. Fichero aparte |
|---|---|---|---|
| Validación con esquema | Ya existe | Hay que extraer el bloque | Esquema nuevo |
| Reescribir la parte de máquina sin tocar la prosa | Trivial | Delicado | Trivial |
| Ficheros obligatorios nuevos | Ninguno | Ninguno | Uno |
| Separación entre lo que lee el agente y lo que aplica el sistema | Clara | Mezclada | Clara |

## Decisión
- Toda regla de un vault que el sistema **aplica** se declara en **`vault.yaml`**, con su esquema (opción 1).
- `schema/AGENTS.md` es **prosa para el agente**: el sistema no le da significado ni deriva de él ningún comportamiento.
- `schema/` contiene solo `AGENTS.md`.

## Consecuencias
- **Positivas:** una sola fuente validada para las reglas del sistema. `AGENTS.md` se puede editar con libertad sin riesgo de romper la configuración.
- **Negativas / costes asumidos:** las reglas de un vault quedan repartidas entre dos ficheros. Las instrucciones que recibe el agente tienen que incluir la parte de `vault.yaml` que le afecta (SCH-005).
- **Impacto en otras secciones o issues:** Gitea \#16 (histórico) (la política de escritura por tipo de página amplía el esquema de `vault.yaml`), Gitea \#20 (histórico) (edición de `vault.yaml` desde la web).
