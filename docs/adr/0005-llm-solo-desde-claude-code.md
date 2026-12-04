# ADR-0005 — Operaciones con LLM solo desde Claude Code vía MCP

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#1 (histórico), Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | — (se derivarán en Gitea \#11 (histórico), Gitea \#12 (histórico), Gitea \#13 (histórico), Gitea \#15 (histórico), Gitea \#20 (histórico)) |

## Contexto
Una vez aceptado que la web escribe (ADR-0002), quedaba por decidir si la web o el servidor también ejecutan operaciones con LLM (ingest, query, lint semántico). Eso implicaría claves de API, coste por tokens en el servidor y una superficie mayor de prompt injection.

## Opciones consideradas
1. **La web dispara operaciones con LLM**, que ejecuta el servidor.
2. **Operaciones con LLM solo desde Claude Code vía MCP**: la web es trabajo humano más operaciones deterministas.

## Decisión
Opción 2. Ni la web ni el servidor invocan LLMs, y el servidor no guarda claves de API de LLM. Ingest, query, archivado de respuestas y lint semántico se ejecutan **solo desde Claude Code** a través del MCP. La web y el servidor sí realizan operaciones **deterministas**: validación, lint determinista, extracción de texto de binarios y reindexado.

## Consecuencias
- Una fuente subida desde la web queda "pendiente de ingerir" (estado computado) hasta que Claude Code la procese (Gitea \#11 (histórico)).
- La web ofrece búsqueda y navegación, pero no "preguntar al sistema" (Gitea \#12 (histórico)).
- El lint se divide en reglas deterministas (servidor/web) y semánticas (Claude Code). Hay que definir cómo se publican los hallazgos semánticos (Gitea \#13 (histórico), Gitea \#15 (histórico)).
- El servidor no tiene coste por tokens (Gitea \#21 (histórico)).
- **Pendiente de confirmar** (Gitea \#19 (histórico)): si los **embeddings** locales de la Fase 2 entran dentro de "sin LLM en el servidor". No generan texto, pero son un modelo.
