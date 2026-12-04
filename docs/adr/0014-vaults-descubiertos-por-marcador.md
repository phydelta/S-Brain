# ADR-0014 — Los vaults se descubren por un marcador en su carpeta

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#4 (histórico) |
| Sustituye a | — |
| Requisitos derivados | REPO-014 a REPO-021 |

## Contexto
El borrador (§4.1) lista en `config/repos.yaml` los vaults que contiene cada repositorio. La issue Gitea \#4 (histórico) pregunta cómo se reconoce una carpeta como vault y cómo se detectan las incoherencias entre la configuración y el contenido: vault listado que no existe, carpeta de vault no listada o vault duplicado en dos repos. Además, el ADR-0008 dejó pendiente dónde se declara el idioma por defecto de un vault.

Restricciones que pesan:
- ALC-012: el contenido es utilizable sin el sistema, así que conviene que un vault se describa a sí mismo.
- ALC-017 y ADR-0012: crear un vault es una función del sistema y no debe exigir editar ficheros a mano.
- ALC-019 y ADR-0012: mover un vault a otro repositorio no requiere cambios de código y debe ser un procedimiento sencillo.
- Los enlaces entre vaults (`[[vault:pagina]]`, Gitea \#7 (histórico)) necesitan nombres de vault únicos y estables.

## Opciones consideradas
1. **Marcador en el vault**: un vault es una carpeta de primer nivel del repositorio que contiene un fichero marcador (`vault.yaml`) con su configuración (idioma por defecto). `repos.yaml` solo lista repositorios y los vaults se descubren.
2. **Lista y marcador**: `repos.yaml` lista los vaults de cada repo (como en el borrador) y cada vault lleva además su marcador. Si no coinciden, es un error.
3. **Solo lista**: la lista de vaults y su idioma están solo en `repos.yaml`. Una carpeta es un vault porque está listada.

## Criterios de evaluación

| Criterio | 1. Marcador | 2. Lista y marcador | 3. Solo lista |
|---|---|---|---|
| Fuentes de verdad sobre qué vaults hay | Una (el contenido) | Dos, que pueden divergir | Una (la configuración) |
| El vault se describe a sí mismo fuera del sistema (ALC-012) | Sí | Sí | No |
| Crear un vault toca la configuración de la instalación | No | Sí | Sí |
| Mover un vault toca la lista de vaults | No | Sí | Sí |
| Incoherencias posibles | Vault duplicado, marcador inválido | Además: listado sin carpeta, carpeta sin listar | Listado sin carpeta |
| Control explícito de qué se publica | Lo que haya en el repo | Explícito | Explícito |

## Decisión
Un vault es una **carpeta de primer nivel de un repositorio de contenido que contiene el fichero `vault.yaml`**. El nombre del vault es el nombre de esa carpeta y es **único en toda la instalación**. `vault.yaml` declara, como mínimo, la versión de su formato y el idioma por defecto del vault (ADR-0008). `repos.yaml` **no lista vaults**: el sistema los descubre en cada repositorio.

## Consecuencias
- **Positivas:**
  - Una sola fuente de verdad. Desaparecen las incoherencias "vault listado que no existe" y "carpeta no listada".
  - Crear un vault (CU-13) solo escribe en el repositorio de contenido, no en la configuración de la instalación.
  - El idioma por defecto viaja con el vault: queda resuelto el punto que el ADR-0008 dejó a Gitea \#4 (histórico) o Gitea \#5 (histórico).
  - Mover un vault no requiere tocar ninguna lista: basta con que su carpeta, con el marcador, aparezca en otro repositorio configurado.
- **Negativas / costes asumidos:**
  - Cualquier carpeta de primer nivel con `vault.yaml` que llegue por git (por ejemplo, por edición externa) pasa a ser un vault servido. No hay una lista que lo autorice.
  - Un vault duplicado en dos repositorios es posible y se trata como incoherencia (REPO-020).
  - No se admiten vaults anidados ni un vault en la raíz del repositorio.
  - Eliminar un vault no es una función del sistema en v1: se hace por edición externa, borrando su carpeta (o su marcador) en git.
- **Impacto en otras secciones o issues:** Gitea \#5 (histórico) (incluye `vault.yaml` en la estructura del vault y puede ampliar sus campos), Gitea \#6 (histórico) (formato del código de idioma), Gitea \#7 (histórico) (los enlaces entre vaults usan el nombre del vault, no el repositorio), Gitea \#13 (histórico) (las incoherencias pueden aparecer también como hallazgos del lint), Gitea \#20 (histórico) (cómo ve el propietario las incoherencias), Gitea \#22 (histórico) (procedimientos de añadir, quitar y mover).

## Notas
El nombre `vault.yaml` es visible (sin punto inicial) a propósito, para que quien abra el repositorio sin el sistema entienda qué carpetas son vaults.
