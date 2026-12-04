# ADR-0002 — La web es de lectura y escritura

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | #1, #20 |
| Sustituye a | Borrador §8 (UI de solo lectura) y la premisa "solo el MCP escribe" de §4.4 |
| Requisitos derivados | — (se derivarán en #20, #24, #17) |

## Contexto
El borrador plantea la UI como un visor de solo lectura: toda escritura pasa por el MCP y la UI tiene un clon propio que solo hace pull. El objetivo del propietario es tener una **web que pueda usar él mismo**, y eso incluye crear y editar contenido.

## Opciones consideradas
1. **Solo lectura en v1** (borrador): la edición queda para más adelante.
2. **Lectura + acciones**: sin editor, pero con acciones como subir fuentes o aprobar propuestas.
3. **Lectura y escritura**: la web también crea y edita contenido.

## Decisión
Opción 3. La web es un cliente de **lectura y escritura** del conocimiento.

## Consecuencias
- Deja de valer la premisa "un único escritor (el MCP)". Ahora hay al menos dos escritores: la web y el MCP. Hay que replantear la arquitectura de clones (#24) y la sincronización y concurrencia (#17).
- Hay que especificar edición, validación al guardar, conflictos web ↔ agente e historial por página (#20).
- Se reabre la decisión del borrador §6.5 (Excalidraw siempre externo) (#9).
- La revisión de propuestas de agentes (`propose_change`) puede hacerse desde la web (#16).
