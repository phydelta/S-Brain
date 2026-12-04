# ADR-0048 — El lint determinista se recalcula solo, no bloquea escrituras y no corrige

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#13 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LINT-001, LINT-008 a LINT-016 |

## Contexto
La issue Gitea \#13 (histórico) pregunta quién ejecuta el lint periódico y con qué frecuencia, si el lint debe bloquear escrituras (como un *pre-commit*) y qué reglas son auto-corregibles.

Restricciones: el lint determinista es un proceso automático sin LLM (ADR-0010, ALC-033, ALC-037). Sus hallazgos son estado computado (ALC-025). Toda escritura ya se valida (ALC-026) y se rechaza si no cumple el formato. El sistema no repara por su cuenta los cambios externos (VAULT-020) ni corrige valores (FM-023).

## Opciones consideradas
**Ejecución**
1. **Tras cada cambio, completo periódico y a petición**: los hallazgos de lo afectado se recalculan al confirmar o incorporar un cambio; una ejecución completa cada 24 horas (configurable) y al cambiar de versión; y a petición desde la web o MCP.
2. **Solo periódico**: una ejecución completa cada cierto tiempo.

**Bloqueo**
1. **No bloquea**: solo la validación de ALC-026 rechaza escrituras; el lint señala.
2. **Bloquea en las reglas de error**: una escritura que deje un hallazgo de error se rechaza.

**Corrección**
1. **Sin corrección automática**: el sistema no modifica el contenido para corregir hallazgos.
2. **Corrección de lo trivial**: por ejemplo, completar `.gitignore` o `.gitattributes`.

## Criterios de evaluación

| Criterio | Elegido | Alternativa |
|---|---|---|
| Hallazgos al día (ALC-025) | Tras cada cambio | Solo periódico: desfase de hasta un día |
| Escrituras rechazadas por problemas de otras páginas | Nunca | Posible: borrar una página bloquearía por los enlaces de otras |
| Coherencia con VAULT-020 y FM-023 | Total | Corregir lo trivial abriría excepciones |

## Decisión
- El sistema recalcula los hallazgos deterministas de lo afectado **tras cada cambio**, ejecuta el lint completo **cada 24 horas** por defecto (configurable) y al arrancar con una versión nueva del sistema o de Mermaid, y lo ejecuta **a petición** desde la web o desde MCP.
- El lint **no bloquea** ninguna escritura. Lo que una escritura no puede romper ya lo impide la validación de ALC-026.
- El sistema **no corrige** hallazgos. Las correcciones se hacen con las operaciones normales de escritura.

## Consecuencias
- **Positivas:** el panel refleja el contenido actual. Las reglas de bloqueo son las de validación, sin un segundo mecanismo.
- **Negativas / costes asumidos:**
  - Un `.gitattributes` incompleto llegado por edición externa hay que corregirlo a mano, aunque la corrección sea obvia.
  - Recalcular tras cada cambio exige saber qué objetos dependen de cada fichero (el grafo de referencias, §12).
- **Impacto en otras secciones o issues:** §12 (Gitea \#19 (histórico): grafo y reindexado), §13 (Gitea \#21 (histórico): latencia), §14 (Gitea \#22 (histórico): configuración de la periodicidad).
