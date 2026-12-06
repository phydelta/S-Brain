# Reglas propias del vault Huerto urbano

Este vault es un ejemplo inventado, en castellano y sin datos personales. Sirve para enseñar las capacidades de S-Brain; no contiene conocimiento real.

## Propósito y alcance

- Recoge conocimiento general sobre cultivar hortalizas en un huerto urbano comunitario: cultivos, técnicas, plagas y planificación.
- Queda fuera todo dato personal, nombres reales de personas y cualquier contenido copiado de webs con derechos de autor.

## Dominios

Las carpetas de `wiki/` agrupan por dominio, no por tipo de página:

- `cultivos/`: plantas concretas (entidades) y su ciclo de vida.
- `tecnicas/`: prácticas de cultivo (compostaje, riego, rotación) y sus diagramas.
- `plagas/`: plagas y métodos para controlarlas.
- `proyectos/`: el bancal comunitario, el calendario y los modelos de planificación.
- `fuentes/`: páginas `source` que resumen cada fuente de `raw/`.
- `general/`: la página de entrada del vault.
- `notas/`: ideas sin desarrollar.

## Etiquetas

Vocabulario recomendado, en minúsculas y con guiones: `cultivo`, `tecnica`, `plaga`, `suelo`, `agua`, `proyecto`, `planificacion`, `diagrama`, `fuente`, `borrador`. Añade la estación (`primavera`, `verano`) en los cultivos.

## Fuentes habituales

- Fichas de siembra en PDF y cuadernos de campo en Markdown. Resume cada una en una página `source` de `fuentes/` con el mismo nombre que la fuente.
- Cita siempre con `[@clave]` y, si es un PDF, con la página (`[@clave, p. 1]`).
- Los datos tabulares (`csv`) se citan, pero no se copian enteros en las páginas.

## Estilo de redacción

- Castellano neutro, frases cortas y títulos descriptivos.
- Empieza cada página con una definición en negrita y un resumen de una línea en `summary`.
- Toda página enlaza a `[[huerto-urbano]]`, la página de entrada.
- Los diagramas llevan `accTitle` y `accDescr`, y un párrafo que explique lo que muestran.

## Qué no hacer

- No inventes datos agronómicos precisos: usa cifras redondas y marca lo dudoso.
- No dejes enlaces rotos salvo el de `control-biologico`, que es una excepción documentada en `vault.yaml`.
- No cites fuentes que no existan en `raw/`.
