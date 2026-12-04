# ADR-0018 — El nombre de una página es único en su vault

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#5 (histórico) |
| Sustituye a | — |
| Requisitos derivados | VAULT-011 a VAULT-016 |

## Contexto
La issue Gitea \#5 (histórico) pide fijar el formato de los nombres de fichero de las páginas (*slugs*) y su ámbito de unicidad: por vault o por carpeta. Con carpetas libres por dominio (ADR-0017), el ámbito decide si un enlace necesita la ruta de la página o le basta su nombre. El borrador usa `[[wikilink]]` sin ruta y `[[vault:pagina]]` entre vaults (§5, §11.5), como Obsidian.

Además:
- Los sistemas de ficheros de Windows y macOS no distinguen mayúsculas de minúsculas por defecto, así que `Postgres.md` y `postgres.md` chocan en un clon.
- El contenido está en castellano: los títulos llevan tildes y eñes, que en un nombre de fichero dan problemas de normalización Unicode (NFC frente a NFD) entre sistemas.

## Opciones consideradas
1. **Único en el vault**: ninguna página del vault repite slug, esté en la carpeta que esté. `[[slug]]` resuelve sin ruta.
2. **Único en la carpeta**: puede haber `redes/glosario.md` y `backend/glosario.md`. Los enlaces necesitan la ruta, o una regla de desambiguación.

## Criterios de evaluación

| Criterio | 1. Único en el vault | 2. Único en la carpeta |
|---|---|---|
| Sintaxis de enlace | `[[slug]]` | `[[carpeta/slug]]` o desambiguación |
| Mover una página de carpeta | No rompe enlaces | Obliga a reescribirlos |
| Compatibilidad con Obsidian (ALC-012) | Comportamiento por defecto | Parcial |
| Libertad para repetir nombres | Ninguna: hay que calificar (`glosario-redes`) | Total |

## Decisión
El slug de una página es **único en su vault**, sea cual sea su carpeta. Su formato es ASCII en minúsculas, con dígitos y guiones (`^[a-z0-9]+(-[a-z0-9]+)*$`, como los nombres de vault de REPO-015), de hasta 80 caracteres. Al crear una página, el slug **se deriva del título** con una transliteración determinista (sin tildes ni eñes). Después **no cambia aunque cambie el título**: solo cambia con un renombrado explícito (ADR-0019). Los nombres de carpeta de `wiki/` y `raw/` siguen el mismo formato.

## Consecuencias
- **Positivas:**
  - Los enlaces no dependen de la carpeta. Reorganizar dominios no rompe nada.
  - No hay choques por mayúsculas ni problemas de normalización Unicode en ningún sistema de ficheros.
  - Las URL de la web y las referencias MCP son estables y legibles.
- **Negativas / costes asumidos:**
  - Dos páginas homónimas en dominios distintos necesitan slugs calificados (`glosario-redes`, `glosario-backend`). El título visible sí puede repetirse.
  - El slug pierde las tildes (`gestion-de-cambios` para "Gestión de cambios"). El título conserva la forma correcta.
  - Un fichero con un nombre fuera de formato o un slug duplicado que llegue por edición externa es una incoherencia que hay que señalar.
- **Impacto en otras secciones o issues:** Gitea \#7 (histórico) (sintaxis de wikilinks sin ruta y de cite-keys), Gitea \#6 (histórico) (relación entre `title` y slug), Gitea \#11 (histórico) (nombre de las páginas que crea el ingest), Gitea \#20 (histórico) (URL de la web).
