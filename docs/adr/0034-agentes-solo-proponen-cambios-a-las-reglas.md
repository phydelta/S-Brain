# ADR-0034 — Un agente solo puede proponer cambios a las reglas de un vault

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#10 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SCH-016 |

## Contexto
Las reglas de un vault están en `schema/AGENTS.md` (instrucciones para el agente) y en `vault.yaml` (reglas que aplica el sistema, ADR-0032), donde Gitea \#16 (histórico) declarará qué puede escribir un agente directamente y qué tiene que proponer. Si un agente pudiera escribir esos ficheros de forma directa, podría cambiar sus propias instrucciones o ampliar sus propios permisos. El borrador (§2) pide desconfiar del output del modelo.

A la vez, un agente es útil para sugerir mejoras a las reglas, por ejemplo un dominio nuevo o una aclaración de estilo detectada durante un ingest.

## Opciones consideradas
1. **Solo mediante propuesta**: el agente puede proponer cambios (ALC-038); nunca los escribe directamente.
2. **Nunca**: solo el propietario, desde la web o por edición externa.
3. **Según la política de Gitea \#16 (histórico)**, como cualquier otro fichero.

## Criterios de evaluación

| Criterio | 1. Solo propuesta | 2. Nunca | 3. Según Gitea \#16 (histórico) |
|---|---|---|---|
| El agente puede ampliar sus permisos | No | No | Sí, si la política lo permite |
| El agente puede sugerir mejoras | Sí, con revisión | No | Sí |
| Esfuerzo | Reutiliza las propuestas (ADR-0009) | Ninguno | Ninguno |

## Decisión
El sistema **nunca acepta una escritura directa** de un agente en `schema/AGENTS.md` ni en `vault.yaml`. Un agente **puede proponer** cambios a esos ficheros, que el propietario aprueba o rechaza desde la web. Esta regla no depende de la política de §9 y ninguna configuración la relaja.

## Consecuencias
- **Positivas:** un agente no puede cambiar sus instrucciones ni sus permisos sin revisión humana.
- **Negativas / costes asumidos:** todo ajuste de las reglas propuesto por el agente pasa por revisión, aunque sea menor.
- **Impacto en otras secciones o issues:** Gitea \#15 (histórico) (la herramienta de escritura rechaza esos ficheros y ofrece la propuesta), Gitea \#16 (histórico) (excepción fija a la política), Gitea \#20 (histórico) (revisión de propuestas sobre ficheros que no son páginas).
