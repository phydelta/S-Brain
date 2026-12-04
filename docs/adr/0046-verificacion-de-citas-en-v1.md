# ADR-0046 — La verificación de citas entra en v1 como regla semántica acotada

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#13 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LINT-031 |

## Contexto
El borrador (§7, §12) dejó abierta la **verificación de citas**: comprobar que una cita `[@cite-key, localizador]` apunta a un texto que está de verdad en la fuente. Es justo el tipo de error que hay que vigilar en lo que escribe un modelo (borrador §2).

El sistema no interpreta los localizadores (LNK-003) y no tiene LLM (ADR-0005). Desde Gitea \#11 (histórico) sí entrega el texto de las fuentes con sus páginas (ING-014) y por partes (ING-016).

## Opciones consideradas
1. **En v1, semántica y acotada**: una regla del lint semántico, `citation-mismatch`, que Claude Code aplica a las citas de las páginas del alcance del lint, con el texto extraído de la fuente.
2. **Fuera de v1**: se deja para cuando haya evidencia de que el modelo inventa citas.
3. **Determinista parcial**: el sistema comprueba solo que el localizador es plausible (por ejemplo, que la página citada no supera el número de páginas).

## Criterios de evaluación

| Criterio | 1. Semántica acotada | 2. Fuera de v1 | 3. Determinista parcial |
|---|---|---|---|
| Detecta citas inventadas | Sí | No | Solo localizadores imposibles |
| Coste | LLM, limitado al alcance del lint | Ninguno | Bajo |
| Cambios en requisitos aprobados | Ninguno | Ninguno | LNK-003 (interpretar localizadores) |
| Depende de | ING-014, ING-016 (ya especificados) | — | Una gramática de localizadores |

## Decisión
La verificación de citas entra en v1 como la regla semántica **`citation-mismatch`**. Claude Code la aplica en cada lint semántico a las citas de las páginas del alcance, con el texto extraído de la fuente. El sistema no interpreta los localizadores.

## Consecuencias
- **Positivas:** las citas sin respaldo aparecen en el panel de lint con su evidencia. El coste crece con los cambios, no con el tamaño del vault (ADR-0047).
- **Negativas / costes asumidos:**
  - Las fuentes sin texto (PDF escaneados, imágenes) no se pueden verificar así.
  - El resultado depende del criterio del modelo. Un `citation-mismatch` es un aviso que revisa el propietario.
- **Impacto en otras secciones o issues:** §6.8 (las reglas comunes describen la regla), §7.3.
