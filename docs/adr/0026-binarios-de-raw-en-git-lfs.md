# ADR-0026 — Los ficheros de `raw/` van a Git LFS, salvo una lista cerrada de formatos de texto

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#8 (histórico) |
| Sustituye a | — |
| Requisitos derivados | BIN-001 a BIN-013 |

## Contexto
Las fuentes de `raw/` incluyen binarios (PDF, imágenes, audio). En un repositorio git normal, cada versión de un binario se guarda para siempre y cada clon la descarga entera. El borrador propone Git LFS desde el primer commit (§5.1) y deja abierta la alternativa de un almacenamiento de objetos externo como MinIO (§11.3, §12). La decisión hay que tomarla **antes del primer commit de contenido**: pasar a LFS después obliga a reescribir el historial.

El borrador decide qué va a LFS con una lista cerrada de extensiones binarias (`*/raw/**/*.pdf`...). La issue Gitea \#8 (histórico) señala que un binario con una extensión no listada (o en mayúsculas, `.PDF`) entraría en el historial normal sin que nadie lo note.

Restricciones que pesan:
- ADR-0007: en v1 todos los repositorios de contenido están en el Gitea del propietario, que admite LFS de forma nativa. No hay cuotas de GitHub de las que preocuparse en v1.
- ALC-012: el contenido es utilizable sin el sistema.
- ALC-023: las fuentes son inmutables, byte a byte.
- REPO-014: los vaults son siempre carpetas de primer nivel del repositorio.

## Opciones consideradas
**Almacenamiento:**
1. **Git LFS en Gitea**: el repositorio guarda punteros y Gitea guarda los objetos.
2. **Almacenamiento de objetos (MinIO)**: en `raw/` queda un fichero de referencia (URL, hash, tamaño y tipo) y el binario vive en un almacén S3.
3. **Git normal con límite de tamaño.**

**Qué va a LFS:**
1. **Todo `raw/` salvo una lista cerrada de extensiones de texto.**
2. **Solo una lista cerrada de extensiones binarias** (borrador).

**Tamaño máximo por fichero:** configurable con 100 MiB por defecto, configurable con 500 MiB por defecto, o sin límite propio.

## Criterios de evaluación

| Criterio | 1. LFS | 2. MinIO | 3. Git normal |
|---|---|---|---|
| Servicios adicionales | Ninguno (Gitea) | Uno, con sus credenciales | Ninguno |
| Contenido autosuficiente en git (ALC-012) | Sí, con `git-lfs` | No: depende del almacén | Sí |
| Crecimiento del repositorio | Solo punteros | Solo referencias | Todo el historial de binarios |
| Integración con git (clon, push, historial) | Nativa | La programa el sistema | Nativa |
| Reversibilidad | Media | Media | Pasar a LFS reescribe el historial |

| Criterio | Todo salvo texto | Lista de binarios |
|---|---|---|
| Binario con extensión no prevista | Va a LFS | Entra en el historial normal |
| Texto con extensión no prevista | Va a LFS (pierde el diff, sin riesgo) | Fuera de LFS |
| Error irreversible posible | No | Sí |

## Decisión
- Los ficheros de `raw/`, incluidos los de `raw/assets/`, se versionan con **Git LFS** en el Gitea del propietario, **desde el primer commit**.
- Van a LFS **todos** los ficheros de `raw/` **salvo** una lista cerrada de extensiones de texto, que se versionan como texto normal. En `raw/` no se convierte ningún final de línea, vaya o no a LFS.
- Fuera de `raw/` no se usa LFS.
- Un único `.gitattributes` en la raíz de cada repositorio aplica estas reglas a todos sus vaults (patrón `/*/raw/**`, coherente con REPO-014).
- El sistema limita el tamaño de cada fichero que registra en `raw/`. El límite es configurable en la instalación y vale **100 MiB** por defecto.
- El almacenamiento de objetos externo queda **fuera de v1**.

## Consecuencias
- **Positivas:**
  - El repositorio solo crece con punteros, y un binario nunca entra por error en el historial normal.
  - Sin conversión de finales de línea, el contenido de una fuente se conserva byte a byte (ALC-023).
  - El hash del puntero LFS (SHA-256) sirve para detectar duplicados y para comprobar la inmutabilidad.
- **Negativas / costes asumidos:**
  - Todo entorno que trabaje con un clon necesita `git-lfs`.
  - Gitea tiene que tener LFS habilitado: es un requisito previo del despliegue.
  - Un formato de texto que no esté en la lista va a LFS y pierde el diff hasta que se añada.
  - Mover un vault (§6.1.6) exige copiar sus objetos LFS.
- **Impacto en otras secciones o issues:** Gitea \#14 (histórico) y Gitea \#22 (histórico) (prerrequisito de Gitea, `git-lfs` en las imágenes, configuración del límite de tamaño, procedimiento de purga), Gitea \#24 (histórico) (clones con o sin binarios descargados), Gitea \#15 (histórico) (cómo pide un agente el contenido de una fuente), Gitea \#21 (histórico) (crecimiento del almacenamiento LFS y copias de seguridad), Gitea \#13 (histórico) (hallazgos: binarios fuera de LFS, `.gitattributes` incorrecto).
