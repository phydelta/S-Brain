# ADR-0029 — Excalidraw queda fuera de v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#9 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DIAG-006 |

## Contexto
El borrador (§6.5) proponía Excalidraw para diagramas dibujados a mano: una página `.md` con `engine: excalidraw` y un fichero `.excalidraw` (JSON) junto a ella, nombrado en la clave `file`. La web solo lo mostraba y nunca lo editaba, porque "solo el MCP escribe".

ADR-0002 hizo la web de lectura y escritura, así que ese motivo ya no aplica. Excalidraw en v1 tendría que resolver, además: validar el JSON y su versión de formato, escribir la página y la escena de forma atómica por MCP y por la web, extraer el texto de la escena para la búsqueda, limitar el tamaño de las imágenes incrustadas (la escena va en `wiki/`, fuera de LFS, BIN-003), e integrar en Blazor un componente React.

Todavía no hay ningún diagrama real que necesite dibujo libre.

## Opciones consideradas
1. **Excalidraw en v1 con editor en la web**: la web embebe el componente oficial para ver y editar.
2. **Excalidraw en v1, solo visor**: se dibuja fuera y se sube el fichero.
3. **Fuera de v1**: se incorpora cuando exista el primer diagrama real que lo necesite.

## Criterios de evaluación

| Criterio | 1. Editor en la web | 2. Solo visor | 3. Fuera de v1 |
|---|---|---|---|
| Esfuerzo en v1 | Alto | Medio | Ninguno |
| Necesidad actual | Sin casos reales | Sin casos reales | — |
| Complejidad del modelo (ficheros asociados, `file`, atomicidad) | Sí | Sí | No |
| Coste de añadirlo después | — | — | Bajo: clave y valor nuevos, sin migración (FM-024) |

## Decisión
Excalidraw queda **fuera de v1** (opción 3). En v1 no hay ficheros asociados a las páginas de diagrama: `wiki/` solo contiene páginas `.md`, y la clave `file` no existe en el esquema de frontmatter.

## Consecuencias
- **Positivas:** el modelo de una página de diagrama es un único fichero. No hay escrituras de varios ficheros ni validación de JSON de escenas en v1.
- **Negativas / costes asumidos:** los bocetos libres no tienen soporte propio en v1. Se pueden guardar como imagen en `raw/assets/` e incrustar con `![[...]]` (LNK-004), sin edición ni búsqueda por su texto.
- **Impacto en otras secciones o issues:** VAULT-010 (sin ficheros asociados en v1), FM-018 y el esquema de §6.3.7 (sin `file`), Gitea \#20 (histórico) (sin editor ni visor de Excalidraw).

## Notas
Si más adelante se incorpora, quedan por decidir los puntos de la issue Gitea \#9 (histórico) que esta decisión aplaza: versión de formato soportada, atomicidad de página y escena, extracción de texto, imágenes incrustadas y editor en la web. El comentario de Gitea \#9 (histórico) que pedía reconsiderar el editor embebido queda respondido con esta decisión.
