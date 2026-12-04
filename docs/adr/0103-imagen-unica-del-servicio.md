# ADR-0103 — El servicio se distribuye como una única imagen de contenedor, con git, git-lfs y el auxiliar de Mermaid dentro

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#22 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DEP-012 a DEP-020 |

## Contexto
El servicio es un solo proceso ASP.NET Core (ARQ-002) que corre en Linux x86-64 dentro de un contenedor (NFR-043). Necesita git y git-lfs para sus clones (ARQ-005, §6.5) y un auxiliar Node que valide Mermaid con `mermaid.parse()` (DEP-008), que puede ser un proceso aparte lanzado por el servicio (ARQ-002, DEP-007). En el servidor del propietario conviven Gitea y el servicio (comentario de Gitea \#22 (histórico)). El borrador (§8) plantea la UI «100 % Docker».

## Opciones consideradas
1. **Imagen única**: .NET, git, git-lfs, Node y el auxiliar en la misma imagen; el auxiliar es un proceso hijo del servicio. Un *compose* de referencia con un solo servicio.
2. **Dos contenedores**: el servicio y el validador Mermaid por separado, unidos por una red interna del *compose*.

## Criterios de evaluación

| Criterio | 1. Imagen única | 2. Dos contenedores |
|---|---|---|
| Piezas que desplegar y vigilar | Una | Dos, y su red |
| Versión de Mermaid común al validador y a la web (DIAG-008) | Garantizada por la imagen | Hay que emparejar dos imágenes |
| Reinicio del auxiliar (NFR-029) | Lo hace el servicio | Lo hace Docker, sin que el servicio lo controle |
| Aislamiento de Node | Menor | Mayor |
| Tamaño de la imagen | Mayor (Node) | Repartido |

## Decisión
Se adopta la **opción 1**. La imagen contiene todo lo que el servicio necesita para funcionar sin descargar nada en ejecución: el runtime de .NET, git, git-lfs, Node, el auxiliar de validación con su versión fijada de Mermaid y los recursos estáticos de la web. El servicio arranca el auxiliar como proceso hijo y lo vigila. Corre sin privilegios. El proyecto entrega un `docker-compose.yml` de referencia con un solo servicio.

## Consecuencias
- **Positivas:** una sola versión que desplegar, en la que todas las piezas encajan. El *compose* de referencia es mínimo.
- **Negativas / costes asumidos:** la imagen es más grande, y una vulnerabilidad de Node obliga a publicar una imagen nueva del servicio.
- **Impacto en otras secciones o issues:** DIAG-008 (versión común), NFR-029 (reinicio del auxiliar), NFR-043 (plataforma).
