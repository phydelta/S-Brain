# ADR-0092 — El visor de fuentes muestra el texto extraído, las imágenes y los PDF con PDF.js servido por el sistema

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-030, UI-031 |

## Contexto
La issue Gitea \#20 (histórico) pide un visor de las fuentes de `raw/` (PDF, imágenes). El sistema extrae el texto de PDF, DOCX y HTML, con páginas (ING-008, ING-014). SEC-039 prohíbe servir ficheros de `raw/` como documento activo del origen de la web: se descargan con `Content-Disposition: attachment` y *sandbox*, y las imágenes van en `<img>`. La web no carga nada de internet (SEC-037).

## Opciones consideradas
1. **Texto extraído e imágenes**, más una **vista del PDF con PDF.js** servido por el sistema, que dibuja el PDF en la página sin abrirlo como documento.
2. **Visor de PDF del navegador** en un marco.
3. **Solo texto extraído e imágenes**; el resto, descarga.

## Criterios de evaluación

| Criterio | 1. Texto + PDF.js | 2. Visor del navegador | 3. Solo texto |
|---|---|---|---|
| Compatible con SEC-039 | Sí: el PDF se lee como datos | No: abre el fichero como documento | Sí |
| Ver tablas, figuras y maquetación del PDF | Sí | Sí | No |
| Coste | Medio | Bajo | Bajo |

## Decisión
Se adopta la **opción 1**. La vista de una fuente muestra sus datos, su nota y su página `source`, y **siempre** su texto extraído por páginas, si lo tiene. Las imágenes se ven dentro de `<img>`. Los formatos de texto se muestran como texto escapado, nunca interpretado (un HTML se ve como código fuente). Los **PDF** se ven además con **PDF.js** servido por el sistema, sin ejecutar el JavaScript que pueda contener el PDF. El resto de formatos solo se descargan.

## Consecuencias
- **Positivas:** se ve el PDF tal cual sin abrir un documento activo.
- **Negativas / costes asumidos:** una librería más (PDF.js) que mantener y fijar.
- **Impacto en otras secciones o issues:** SEC-038 (la CSP admite el *worker* de PDF.js del propio origen).
