# ADR-0044 — Los hallazgos semánticos los registra Claude Code y los guarda el sistema, fuera de git

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#13 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LINT-002, LINT-025, LINT-027 a LINT-030 |

## Contexto
En Gitea \#1 (histórico) se decidió separar el lint en reglas deterministas, que ejecuta el sistema, y semánticas (contradicciones, afirmaciones obsoletas, conceptos sin página, verificación de citas), que solo ejecuta Claude Code (ADR-0005). Falta decidir cómo se publican los hallazgos semánticos para que la web los muestre.

Los hallazgos deterministas son estado computado (ALC-025): se recalculan del contenido. Los semánticos no: recalcularlos exige un LLM, y cada ejecución puede dar un resultado distinto. Necesitan además un estado (resuelto, descartado) para no repetir falsos positivos.

## Opciones consideradas
1. **Almacén del sistema**: Claude Code registra los hallazgos por MCP. El sistema los guarda como datos de la instalación, fuera de los repositorios de contenido, con su estado. La web los lista.
2. **Versionados en el vault**: los hallazgos se guardan en un fichero del vault (por ejemplo, `lint.md`) y se versionan.
3. **No se guardan**: solo existen en la sesión de Claude Code.

## Criterios de evaluación

| Criterio | 1. Almacén | 2. En el vault | 3. No se guardan |
|---|---|---|---|
| La web los muestra | Sí | Sí | No |
| Estado (resuelto, descartado) | Sí | Sí, con un commit por cambio | No |
| Ruido en git | Ninguno | Un commit por lint y por cambio de estado | Ninguno |
| Estructura del vault (§6.2) | Sin cambios | Fichero nuevo en la raíz | Sin cambios |
| Se pierde si se pierde la instalación | Sí, salvo copia de seguridad | No | — |

## Decisión
- Claude Code **registra** los hallazgos semánticos por MCP, con su evidencia. El sistema los valida contra el catálogo y los **guarda** como datos de la instalación, fuera de los repositorios de contenido y sin versionarlos.
- Cada hallazgo semántico tiene un estado: abierto, resuelto o descartado. El propietario lo cambia desde la web; Claude Code solo puede marcarlo como resuelto.
- El sistema calcula si un hallazgo abierto está desactualizado (sus páginas cambiaron después) y no duplica un hallazgo con la misma identidad.

## Consecuencias
- **Positivas:** la web tiene un panel de lint completo. Los falsos positivos descartados no reaparecen mientras el contenido no cambie. Los repositorios no se llenan de commits de lint.
- **Negativas / costes asumidos:**
  - Es el primer dato de la instalación que no se puede reconstruir a partir de los repositorios. Tiene que entrar en las copias de seguridad.
  - Si se edita un vault desde otra instalación (por ejemplo, para pruebas), sus hallazgos semánticos no viajan con él.
- **Impacto en otras secciones o issues:** §5 (Gitea \#24 (histórico): dónde vive el almacén), §8.2 (Gitea \#15 (histórico): herramientas de registro y cierre), §8.3 (Gitea \#20 (histórico): panel), §13 (Gitea \#21 (histórico): copias de seguridad).
