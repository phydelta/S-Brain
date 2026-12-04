# ADR-0045 — Las excepciones al lint determinista se declaran en `vault.yaml`

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#13 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LINT-017 a LINT-020; amplía REPO-018 |

## Contexto
Algunas reglas deterministas dan falsos positivos legítimos: una página de entrada que nadie enlaza (`orphan-page`), o un enlace a una página que todavía no existe a propósito (`broken-link`). La issue Gitea \#13 (histórico) pregunta cómo aceptar un hallazgo sin que sea un «flag manual» que contradiga el estado computado (borrador §2, ALC-025).

Las reglas que aplica el sistema en un vault se declaran en `vault.yaml` (ADR-0032), y un agente solo puede proponer cambios a ese fichero (ADR-0034).

## Opciones consideradas
1. **Excepciones en `vault.yaml`**: el propietario declara excepciones (regla, fichero, motivo), versionadas. El hallazgo se sigue calculando, pero se muestra como aceptado.
2. **Almacén del sistema**: las aceptaciones se guardan como datos de la instalación, fuera de git, como los hallazgos semánticos.
3. **Sin supresión en v1**: un hallazgo solo desaparece corrigiendo el contenido.

## Criterios de evaluación

| Criterio | 1. `vault.yaml` | 2. Almacén | 3. Sin supresión |
|---|---|---|---|
| Coherencia con ALC-025 | El hallazgo se sigue calculando; la excepción es configuración declarada | Un estado editable fuera del contenido | Total |
| Versionado y revisable | Sí, en git | No | — |
| Viaja con el vault | Sí | No | — |
| Un agente puede ocultar sus propios problemas | No: solo propone (SCH-016) | Depende de la interfaz | No |
| Ruido en el panel | Bajo | Bajo | Alto con reglas discutibles |

## Decisión
- `vault.yaml` admite una lista `lint.exceptions`, con regla, fichero, elemento opcional y motivo.
- Solo se pueden exceptuar reglas de severidad aviso o info. Un error se corrige.
- El hallazgo exceptuado se sigue calculando, marcado como aceptado, y se excluye por defecto de listados y recuentos.
- Una excepción que ya no cubre ningún hallazgo produce un hallazgo informativo, para que se borre.

## Consecuencias
- **Positivas:** las excepciones son explícitas, con motivo, en el historial de git y junto al vault. El estado computado sigue intacto.
- **Negativas / costes asumidos:** aceptar un hallazgo es un commit en `vault.yaml`. Desde Claude Code solo se puede proponer.
- **Impacto en otras secciones o issues:** §6.1.3 (REPO-018: el esquema de `vault.yaml` incluye `lint`), §8.3 (Gitea \#20 (histórico): aceptar un hallazgo desde la web edita `vault.yaml`), §9 (Gitea \#16 (histórico)).
