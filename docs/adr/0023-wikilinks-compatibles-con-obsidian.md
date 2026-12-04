# ADR-0023 — Wikilinks compatibles con Obsidian, resueltos por slug; embeds solo de imágenes

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#7 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LNK-002, LNK-004, LNK-006, LNK-007, LNK-009, LNK-013, LNK-019 |

## Contexto
El borrador usa `[[wikilink]]` para los enlaces internos (§5) y se inspira en Obsidian sin depender de él (§3, ALC-013). La issue Gitea \#7 (histórico) pregunta si la compatibilidad con Obsidian es un objetivo, cómo se resuelve un enlace (por slug, por título o por alias, y con qué tratamiento de mayúsculas y tildes) y si hay embeds (`![[...]]`) de imágenes, diagramas o páginas.

Ya está decidido que:
- el slug es único en el vault y los enlaces no dependen de la carpeta (ADR-0018);
- no hay alias (ADR-0019);
- el contenido debe poder usarse sin el sistema (ALC-012).

## Opciones consideradas
**Sintaxis de los enlaces:**
1. **Wikilinks compatibles con Obsidian**: `[[slug]]`, `[[slug|texto]]`, `[[slug#sección]]`, resueltos solo por slug.
2. **Enlaces markdown estándar**: `[texto](ruta/relativa.md)`.

**Embeds:**
1. **Solo imágenes de `raw/assets/`**: `![[imagen.png]]`.
2. **Imágenes, páginas y diagramas** (transclusión).
3. **Sin embeds**: imágenes con `![alt](ruta)`.

## Criterios de evaluación

| Criterio | Wikilinks | Markdown estándar |
|---|---|---|
| Coherencia con el ADR-0018 (enlace sin ruta) | Total | No: mover una página rompe sus enlaces |
| Se ven como enlaces al abrir el fichero en Gitea | No | Sí |
| Funcionan al abrir el vault en Obsidian | Sí, dentro del vault | Sí |
| Esfuerzo de escritura para el agente y el propietario | Bajo | Hay que calcular rutas relativas |

| Criterio | Solo imágenes | Imágenes y páginas | Sin embeds |
|---|---|---|---|
| Complejidad (ciclos, profundidad, indexación) | Baja | Alta | Nula |
| Compatibilidad con Obsidian | Sí | Sí | Parcial |
| La ruta depende de la carpeta de la página | No | No | Sí |

## Decisión
- Los enlaces del texto son **wikilinks con la sintaxis de Obsidian**: `[[slug]]`, `[[slug|texto]]` y `[[slug#sección]]`.
- Un enlace se resuelve **solo por slug exacto**: no por título ni por alias, y sin plegar mayúsculas ni tildes. Un destino que no tiene formato de slug (`[[VLAN]]`, `[[Gestión]]`) es un error de sintaxis.
- En v1, los **embeds** (`![[...]]`) solo admiten **imágenes de `raw/assets/`**. Incrustar páginas o diagramas queda fuera de v1.
- La compatibilidad con Obsidian es un objetivo **parcial**: al abrir un vault en Obsidian deben funcionar los enlaces dentro del vault y las imágenes incrustadas. Los enlaces entre vaults (ADR-0025) y las citas (ADR-0024) son extensiones que Obsidian no resuelve. Obsidian sigue sin ser una dependencia (ALC-013).

## Consecuencias
- **Positivas:** los enlaces sobreviven a la reorganización de carpetas, son fáciles de escribir y se pueden validar de forma estricta. El vault se puede abrir en Obsidian.
- **Negativas / costes asumidos:**
  - Al ver un fichero directamente en Gitea, los wikilinks aparecen como texto.
  - Quien escriba a mano tiene que usar el slug y no el título: `[[gestion-de-cambios|Gestión de cambios]]`.
  - Un enlace escrito en Obsidian con el título (`[[Gestión de cambios]]`) es un error de sintaxis hasta que se corrija.
- **Impacto en otras secciones o issues:** Gitea \#9 (histórico) (cómo se enlazan los diagramas, que son páginas), Gitea \#20 (histórico) (render de wikilinks, enlaces rotos e imágenes; ayuda para elegir el slug en el editor), Gitea \#13 (histórico) (hallazgos de sintaxis y de enlaces rotos), Gitea \#19 (histórico) (grafo y backlinks).
