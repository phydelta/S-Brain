# ADR-0087 — El frontmatter se edita en un formulario generado a partir de su esquema

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-034 |

## Contexto
El frontmatter tiene un esquema cerrado por tipo de página, con un mapa `extra` libre (ADR-0022, §6.3.7), y el sistema lo serializa de forma canónica (FM-022). Sus referencias (`sources`, `based_on`, `source`) tienen que existir (FM-013). La issue Gitea \#20 (histórico) pregunta si se edita como formulario validado contra el esquema.

## Opciones consideradas
1. **Formulario generado del esquema**, con un campo por clave según el tipo, y `extra` como texto YAML.
2. **YAML en el editor de texto**, junto al cuerpo, validado al guardar.
3. **Formulario con opción de pasar a YAML**.

## Criterios de evaluación

| Criterio | 1. Formulario | 2. YAML | 3. Ambos |
|---|---|---|---|
| Errores de sintaxis YAML | Imposibles (salvo en `extra`) | Posibles | Posibles en modo YAML |
| Ayuda con valores válidos (tipos, idiomas, cite-keys, slugs) | Selectores con autocompletado | Solo al validar | En modo formulario |
| Diverge del esquema | No: se genera de él | — | No |
| Coste | Medio | Bajo | Alto |

## Decisión
Se adopta la **opción 1**. El frontmatter se edita en un **formulario generado del esquema** de §6.3.7 para el tipo elegido. Las referencias se eligen con autocompletado entre las existentes, y el mapa `extra` se edita como texto YAML validado. El sistema serializa el resultado según FM-022.

## Consecuencias
- **Positivas:** el propietario no puede escribir un frontmatter mal formado, y el formulario no puede divergir del esquema.
- **Negativas / costes asumidos:** quien prefiera escribir el YAML a mano lo hace fuera del sistema (ALC-012). Cambiar el tipo de una página reorganiza el formulario y puede dejar claves que el nuevo tipo no admite, que se señalan antes de guardar.
- **Impacto en otras secciones o issues:** §6.3.7 (el esquema se usa también para generar el formulario).
