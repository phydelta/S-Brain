# ADR-0005 — Operaciones con LLM solo desde Claude Code vía MCP

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | #1, #20 |
| Sustituye a | — |
| Requisitos derivados | — (se derivarán en #11, #12, #13, #15, #20) |

## Contexto
Una vez aceptado que la web escribe (ADR-0002), quedaba por decidir si la web o el servidor también ejecutan operaciones con LLM (ingest, query, lint semántico). Eso implicaría claves de API, coste por tokens en el servidor y una superficie mayor de prompt injection.

## Opciones consideradas
1. **La web dispara operaciones con LLM**, que ejecuta el servidor.
2. **Operaciones con LLM solo desde Claude Code vía MCP**: la web es trabajo humano más operaciones deterministas.

## Decisión
Opción 2. Ni la web ni el servidor invocan LLMs, y el servidor no guarda claves de API de LLM. Ingest, query, archivado de respuestas y lint semántico se ejecutan **solo desde Claude Code** a través del MCP. La web y el servidor sí realizan operaciones **deterministas**: validación, lint determinista, extracción de texto de binarios y reindexado.

## Consecuencias
- Una fuente subida desde la web queda "pendiente de ingerir" (estado computado) hasta que Claude Code la procese (#11).
- La web ofrece búsqueda y navegación, pero no "preguntar al sistema" (#12).
- El lint se divide en reglas deterministas (servidor/web) y semánticas (Claude Code). Hay que definir cómo se publican los hallazgos semánticos (#13, #15).
- El servidor no tiene coste por tokens (#21).
- **Pendiente de confirmar** (#19): si los **embeddings** locales de la Fase 2 entran dentro de "sin LLM en el servidor". No generan texto, pero son un modelo.
