# ADR-0118 — Versionado independiente de la API HTTP y entrega incremental

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-12-05 |
| Decisor | phydelta |
| Issue | #16 |
| Sustituye a | ADR-0069, solo en el acoplamiento de versiones y el momento de publicación de las rutas |
| Requisitos derivados | API-002, API-003, API-005, API-010, DEP-037 |

## Contexto

La especificación fijaba a la vez `/api/v1/`, igualdad de versiones mayores entre HTTP y MCP, y un contrato MCP `0.N` en v0. El servicio de #16 es la base de #17, #18 y #20, pero no implementa el catálogo funcional de todas esas issues.

## Opciones consideradas

1. Versionar HTTP de forma independiente y publicar cada ruta cuando exista su operación.
2. Usar `/api/v0/` en v0 para conservar la igualdad de versiones mayores.
3. Publicar todas las rutas desde #16 aunque algunas operaciones todavía no existan.

## Criterios de evaluación

| Criterio | 1. Independiente e incremental | 2. Mayor común | 3. Rutas anticipadas |
|---|---|---|---|
| Conserva `/api/v1/` con MCP `0.N` | Sí | No | Depende de la versión elegida |
| OpenAPI solo promete operaciones ejecutables | Sí | Compatible | No |
| Permite evolucionar el adaptador sin renombrar rutas HTTP | Sí | No | Depende de la versión elegida |

## Decisión

La API empieza en `/api/v1/`, con versión HTTP independiente de MCP. OpenAPI publica la versión HTTP y solo las rutas operativas. El estado público distingue ambas versiones y la del sistema; no publica datos de la instalación. Se mantiene la correspondencia de entradas y salidas para cada operación ya implementada, sin respuestas simuladas para cubrir el catálogo a medias.

## Consecuencias

- **Positivas:** el adaptador puede comprobar por separado la compatibilidad HTTP y la versión del contrato MCP.
- **Negativas / costes asumidos:** una entrega de desarrollo no atiende todo el catálogo de su hito; los pendientes se trazan en sus issues de integración.
- **Impacto en otras secciones o issues:** #17 consume las rutas que ya existen; #18 incorpora `submit_ingest` y `archive_answer` y sus rutas al entregar sus operaciones. No se altera el catálogo cerrado final de v0.
