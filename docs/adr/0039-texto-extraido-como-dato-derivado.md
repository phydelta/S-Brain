# ADR-0039 — El sistema extrae el texto de las fuentes como dato derivado, no versionado

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#11 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ING-007 a ING-016 |

## Contexto
La issue Gitea \#11 (histórico) pregunta quién extrae el texto de los binarios (PDF, DOCX...) y dónde se guarda. En Gitea \#1 (histórico) se decidió que esa extracción, al ser determinista, puede hacerla el sistema al subir la fuente.

Restricciones: las fuentes son inmutables (ALC-023) y su nombre es único en el vault sin contar la extensión (VAULT-023), así que un `paper.txt` junto a `paper.pdf` chocaría con él. Los datos derivados no se versionan (VAULT-004). El backend es .NET, con auxiliares en otro runtime solo si no hay alternativa (ADR-0013). Las citas usan localizadores como `p. 12` (LNK-003), así que el agente necesita saber en qué página está cada fragmento.

## Opciones consideradas
1. **Extracción por el sistema, como dato derivado**: el sistema extrae el texto con bibliotecas deterministas, lo guarda en los datos derivados (VAULT-004) y lo entrega al agente con la numeración de páginas. Si se pierde, se recalcula.
2. **Extracción por el sistema, versionada**: el texto se guarda en el repositorio, junto a la fuente o en otra carpeta.
3. **Extracción por el agente**: el sistema entrega el fichero original y Claude Code lo lee con sus propias herramientas.

## Criterios de evaluación

| Criterio | 1. Sistema, derivado | 2. Sistema, versionado | 3. Agente |
|---|---|---|---|
| Coherencia con VAULT-004 y VAULT-023 | Total | Choca con los nombres o añade otra carpeta | Total |
| Coste de contexto para el agente | Bajo: texto con páginas | Bajo | Alto: binarios por MCP |
| Mismo texto en cada lectura | Sí, con la misma versión del extractor | Sí | No garantizado |
| Peso en el repositorio | Ninguno | Duplica el contenido | Ninguno |
| Búsqueda en el texto de las fuentes (Gitea \#19 (histórico)) | Posible | Posible | No |

## Decisión
- El sistema **extrae el texto** de PDF con capa de texto, DOCX y HTML, sin LLM ni servicios externos. Los formatos de texto de BIN-002 se entregan tal cual.
- El texto extraído es un **dato derivado**: no se versiona y se puede reconstruir. Se identifica por el hash de la fuente y la versión del extractor.
- El sistema lo entrega al agente con la numeración de páginas cuando el formato la tiene, y por partes si es largo. El fichero original sigue disponible.
- Lo que no tiene texto extraíble (imágenes, PDF escaneados, audio, vídeo, formatos sin extractor) se marca como **sin texto**, con el motivo. El OCR y la transcripción quedan fuera de v1.

## Consecuencias
- **Positivas:** el agente recibe un texto manejable y estable, con páginas para citar. El repositorio no crece. La búsqueda (Gitea \#19 (histórico)) puede indexar el texto de las fuentes.
- **Negativas / costes asumidos:**
  - Hacen falta bibliotecas de extracción .NET para PDF, DOCX y HTML, y fijar su versión: cambiarla puede cambiar el texto extraído.
  - Las fuentes sin texto (un PDF escaneado) requieren que el agente lea el original o que el propietario registre además una transcripción como otra fuente.
- **Impacto en otras secciones o issues:** §5 (Gitea \#24 (histórico): dónde se ejecuta y se guarda la extracción), §8.2 (Gitea \#15 (histórico): lectura de fuentes por partes), §12 (Gitea \#19 (histórico): indexar el texto de las fuentes), §13 (Gitea \#21 (histórico): coste de la extracción en fuentes grandes).
