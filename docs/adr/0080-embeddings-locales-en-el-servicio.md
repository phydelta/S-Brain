# ADR-0080 — Los embeddings de la Fase 2 se calculan con un modelo local dentro del servicio

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#19 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SRCH-030 a SRCH-033 |

## Contexto
ADR-0005 dejó pendiente de confirmar si los embeddings locales de la Fase 2 entran en «sin LLM en el servidor»: un modelo de embeddings no genera texto, pero es un modelo. El acceso es solo por LAN/VPN y el servicio no abre conexiones fuera (ADR-0004, SEC-007). DEP-011 pide acceder al modelo por `IEmbeddingGenerator`. El contenido está en castellano y en inglés (ALC-032). El propietario confirma que **admite un modelo de embeddings local en el servidor**.

## Opciones consideradas
1. **Modelo local dentro del servicio** (ONNX Runtime), multilingüe y pequeño.
2. **Modelo local en un Ollama de la LAN**, como pieza aparte.
3. **API externa de embeddings**.

## Criterios de evaluación

| Criterio | 1. En el servicio | 2. Ollama | 3. API externa |
|---|---|---|---|
| Coherencia con ADR-0004, ADR-0005 y SEC-007 | Total | Total | No: el contenido sale de la LAN |
| Piezas que desplegar | Ninguna más | Un servicio más | Una clave y una cuenta |
| Rendimiento en CPU con un modelo pequeño | Suficiente para miles de páginas | Similar | Alto |
| Coste por uso | Nulo | Nulo | Por token |
| Reproducibilidad (modelo fijado) | Total | Depende de la versión de Ollama | Depende del proveedor |

## Decisión
Se adopta la **opción 1**. En la Fase 2, los embeddings se calculan con un **modelo local multilingüe** que corre **dentro del servicio**, sin red, a través de `IEmbeddingGenerator` (DEP-011). Esto **confirma** que los embeddings locales caben en ADR-0005: el servidor sigue sin generar texto con LLM y sin guardar claves de LLM. El modelo inicial candidato es **`multilingual-e5-small`** (384 dimensiones); el elegido se fija al implementar la Fase 2 con el conjunto de consultas de prueba. Los vectores llevan el identificador del modelo, y cambiar de modelo obliga a recalcularlos todos.

## Consecuencias
- **Positivas:** sin dependencias externas ni coste por uso. El contenido no sale del servidor.
- **Negativas / costes asumidos:** el servicio carga un modelo de unos cientos de MB y consume CPU al indexar. Hay que versionar y distribuir el fichero del modelo con el servicio o en el volumen.
- **Impacto en otras secciones o issues:** §13 (Gitea \#21 (histórico): memoria y CPU), §14 (Gitea \#22 (histórico): dónde va el fichero del modelo). Resuelve el punto pendiente de ADR-0005.
