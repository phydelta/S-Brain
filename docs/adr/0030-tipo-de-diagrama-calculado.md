# ADR-0030 — El tipo de diagrama se calcula; sin `diagram_type` en el frontmatter

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#9 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DIAG-021; cambios en FM-018 y FM-022 |

## Contexto
El borrador (§6.1, §6.2) proponía `diagram_type` con valores como `architecture`, `network`, `sequence`, `er` o `flowchart`, y sugería usar `diagram_type` o `engine` indistintamente para indicar el motor. FM-018 dejó para Gitea \#9 (histórico) si `diagram_type` es obligatoria, opcional o no se admite.

Esos valores mezclan dos cosas:
- El **tipo sintáctico** del diagrama (`flowchart`, `sequence`, `er`...). Lo determina la primera palabra del bloque Mermaid, y `mermaid.parse()` lo devuelve (ADR-0028).
- La **categoría temática** (`architecture`, `network`, `deployment`). Un diagrama de red se dibuja con un `flowchart`. Es lo mismo que expresan la carpeta del dominio (ADR-0017) y las etiquetas (FM-010).

ADR-0020 ya estableció el criterio de no guardar en el frontmatter lo que se puede calcular, para que no pueda contradecir al contenido.

## Opciones consideradas
1. **Eliminar `diagram_type`**: el tipo sintáctico es estado calculado y la categoría temática va en `tags`.
2. **`diagram_type` opcional, con valores cerrados.**
3. **`diagram_type` opcional, texto libre.**

## Criterios de evaluación

| Criterio | 1. Eliminar | 2. Opcional cerrado | 3. Opcional libre |
|---|---|---|---|
| Puede contradecir al bloque | No | Sí | Sí |
| Solapamiento con carpetas y etiquetas | Ninguno | Alto | Alto |
| Una página con varios bloques de tipos distintos | Se calcula por bloque | Un único valor | Un único valor |
| Filtros por tipo en la web | Sobre el tipo calculado | Sobre el campo | Sobre el campo |

## Decisión
- `diagram_type` **no existe** en el esquema de frontmatter (opción 1). El sistema calcula el tipo de cada bloque Mermaid con el parser.
- `engine` es la única clave propia de las páginas `diagram` en v1, y nombra el motor.
- La categoría temática se expresa, si se quiere, con `tags` o con la carpeta del dominio.

## Consecuencias
- **Positivas:** un campo menos que mantener coherente. Los filtros por tipo siempre coinciden con lo que se dibuja, también en páginas que no son `diagram` y en páginas con varios bloques.
- **Negativas / costes asumidos:** los diagramas importados con `diagram_type` en el frontmatter se rechazan hasta que se quite o se pase a `extra` (FM-004). No hay vocabulario cerrado de categorías temáticas.
- **Impacto en otras secciones o issues:** FM-018, FM-022 y el esquema de §6.3.7 (se eliminan `diagram_type` y `file`, este por ADR-0029), Gitea \#19 (histórico) (filtro por tipo de diagrama), Gitea \#20 (histórico) (vistas por tipo).

## Notas
Eliminar `diagram_type` del esquema de §6.3.7 no requiere la migración de FM-024: el esquema todavía no está aprobado y no hay páginas escritas con él.
