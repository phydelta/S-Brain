# Vault de ejemplo: huerto urbano

Repositorio de contenido de demostración de S-Brain. Contiene un único vault, `demo`, con un tema inventado y neutro («huerto urbano») que enseña todas las capacidades del formato: tipos de página, enlaces, citas, fuentes, Markdown variado y diagramas Mermaid. No contiene datos reales ni de personas.

Este `README.md` está en la raíz del repositorio y no dentro del vault porque `demo/` solo admite los ficheros del formato (`vault.yaml`, `index.md`, `log.md`, `schema/`, `wiki/` y `raw/`). La imagen Docker lo copia al clon de demostración (`docker/docker-entrypoint.sh`).

## Estructura

| Ruta | Qué contiene |
|---|---|
| `demo/vault.yaml` | Idioma, título y la excepción de lint del enlace roto deliberado |
| `demo/schema/AGENTS.md` | Reglas propias del vault para los agentes |
| `demo/index.md`, `demo/log.md` | Índice y registro generados con el código del núcleo |
| `demo/wiki/` | 19 páginas en carpetas por dominio |
| `demo/raw/` | Tres fuentes y una imagen en `raw/assets/` |
| `.gitignore`, `gitattributes.demo` | `.kb/` ignorado y reglas Git LFS de BIN-005 |

`gitattributes.demo` se guarda con otro nombre porque el repositorio S-Brain no usa Git LFS. El entrypoint lo renombra a `.gitattributes` y ejecuta `git lfs install --local` antes del primer commit, de modo que el PDF entra por LFS dentro del contenedor.

## Qué demuestra cada página

### Todos los tipos de página

| Tipo | Páginas |
|---|---|
| `entity` | `tomate`, `lechuga`, `pulgon`, `bancal-comunitario` |
| `concept` | `huerto-urbano`, `rotacion-de-cultivos`, `compostaje`, `riego-por-goteo`, `control-biologico`, `nota-suelta` |
| `source` | `ficha-siembra-tomate`, `diario-del-bancal` |
| `synthesis` | `calendario-de-siembra` |
| `diagram` | `flujo-del-compostaje`, `secuencia-de-riego`, `estados-de-una-planta`, `clases-del-huerto`, `modelo-de-datos-del-huerto`, `plan-de-temporada` |

### Páginas por carpeta

| Página | Qué enseña |
|---|---|
| `general/huerto-urbano` | La página «hub»: enlaza a todas las demás y recibe la mayoría de los enlaces entrantes. Wikilinks con alias, a secciones y dentro de tablas (`\|`), listas anidadas, citas y autoenlaces |
| `cultivos/tomate` | Tabla, listas anidadas, tachado, citas con localizador, enlace externo con texto y enlace a sección de otra página |
| `cultivos/lechuga` | Lista de tareas, énfasis y enlace a la sección de otra página |
| `cultivos/estados-de-una-planta` | Diagrama de estados |
| `tecnicas/rotacion-de-cultivos` | Lista numerada y nota al pie |
| `tecnicas/compostaje` | Tabla, bloque de código Python y enlace a sección |
| `tecnicas/riego-por-goteo` | Bloques de código YAML y bash y una cita con dos fuentes |
| `tecnicas/flujo-del-compostaje` | Diagrama de flujo |
| `tecnicas/secuencia-de-riego` | Diagrama de secuencia |
| `plagas/pulgon` | Listas, enlaces entrantes y un enlace externo sin formato |
| `plagas/control-biologico` | El enlace roto deliberado a `[[mildiu]]` |
| `proyectos/bancal-comunitario` | Imagen del vault (`raw/assets/huerto/esquema-del-bancal.svg`), lista de tareas, `extra` en el frontmatter y un autoenlace de correo de ejemplo |
| `proyectos/calendario-de-siembra` | Síntesis de varias fuentes, con tabla que mezcla citas y wikilinks |
| `proyectos/plan-de-temporada` | Diagrama de Gantt |
| `proyectos/clases-del-huerto` | Diagrama de clases |
| `proyectos/modelo-de-datos-del-huerto` | Diagrama entidad-relación |
| `fuentes/ficha-siembra-tomate` | Página `source` de un PDF guardado con Git LFS |
| `fuentes/diario-del-bancal` | Página `source` de una fuente de texto |
| `notas/nota-suelta` | La página huérfana deliberada: no la enlaza ninguna otra |

### Fuentes

| Cite-key | Fichero | Notas |
|---|---|---|
| `ficha-siembra-tomate` | `raw/documentos/ficha-siembra-tomate.pdf` | PDF de una página, por Git LFS |
| `diario-del-bancal` | `raw/notas/diario-del-bancal.md` | Texto, fuera de LFS |
| `cosechas-de-ejemplo` | `raw/datos/cosechas-de-ejemplo.csv` | Se cita, pero no tiene página `source`: figura como pendiente de ingerir |

### Casos deliberados del lint

- **Enlace roto:** `[[mildiu]]` en `control-biologico`, declarado como excepción en `demo/vault.yaml` (LINT-017).
- **Página huérfana:** `nota-suelta` (`orphan-page`, aviso).
- **Fuente pendiente:** `cosechas-de-ejemplo` (`source-pending`, informativo).
- Todos los bloques Mermaid son válidos para la versión fijada y llevan `accTitle` y `accDescr`.
