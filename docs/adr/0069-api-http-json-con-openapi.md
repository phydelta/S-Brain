# ADR-0069 — API HTTP/JSON con OpenAPI, con una operación por herramienta MCP

> [ADR-0118](0118-versionado-independiente-de-la-api-http.md) sustituye el acoplamiento de versiones y precisa el momento de publicación de las rutas. El resto de la decisión sigue vigente.

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#24 (histórico) |
| Sustituye a | — |
| Requisitos derivados | API-001 a API-012 |

## Contexto
Con ADR-0055 y ADR-0067, el proceso MCP local llega al servicio por LAN/VPN. En Gitea \#15 (histórico), el propietario pidió que las herramientas MCP se correspondan 1:1 con operaciones de una API reutilizable por futuros conectores. El contrato MCP (§8.2) ya define entradas, salidas y errores. Los ficheros de la máquina del propietario (`file_path`, `save_to`) solo los puede manejar el proceso local (MCP-034, MCP-035).

## Opciones consideradas
1. **HTTP/JSON con OpenAPI**: una ruta por herramienta, con la misma entrada y salida JSON que el contrato MCP, y descrita con OpenAPI. El proceso MCP traduce y maneja él mismo los ficheros locales.
2. **MCP por HTTP en el servicio**: el servicio expone el propio MCP (*Streamable HTTP*) y el proceso local es un puente stdio ↔ HTTP.
3. **gRPC**.

## Criterios de evaluación

| Criterio | 1. HTTP/JSON | 2. MCP por HTTP | 3. gRPC |
|---|---|---|---|
| Correspondencia con las herramientas MCP | 1:1 | Idéntica | 1:1 |
| Uso desde scripts y otros clientes | Sencillo (`curl`, cualquier lenguaje) | Exige un cliente MCP | Exige generar clientes |
| Contrato publicado y verificable | OpenAPI | Lista de herramientas MCP | `.proto` |
| Ficheros grandes | Subida y descarga binarias aparte | Por el puente | *Streaming* |
| Depuración | Sencilla | Media | Más difícil |

## Decisión
El servicio expone una **API HTTP/JSON** descrita con **OpenAPI 3.1**. Cada herramienta MCP tiene **una ruta** (`POST /api/v1/ops/<herramienta>`) cuya entrada y salida JSON son las del contrato MCP. Los ficheros binarios viajan aparte, con subida y descarga binarias. Es una API de operaciones, no de recursos: se elige la correspondencia exacta con el contrato MCP por encima del estilo REST clásico, para que la API y el MCP no puedan divergir. La versión mayor va en la ruta y sigue a la del contrato MCP (ADR-0060).

## Consecuencias
- **Positivas:** el proceso MCP es un traductor mecánico. Un futuro conector o un script usan la misma API sin MCP.
- **Negativas / costes asumidos:** no se aprovecha la caché de HTTP ni la semántica de `GET`, innecesarias en una LAN mono-usuario. Hay que mantener la API y el contrato MCP alineados (se generan de las mismas definiciones).
- **Impacto en otras secciones o issues:** §8.2 (el proceso MCP traduce a esta API), §10 (Gitea \#18 (histórico): autenticación de la API), §11 (Gitea \#17 (histórico): el *webhook* de Gitea es otra ruta del servicio, fuera de esta API).
