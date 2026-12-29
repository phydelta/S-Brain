# ADR-0114 — El roadmap tiene una entrega v0 incluida en v1, que es el producto completo; lo `Futuro` no tiene compromiso

| Campo | Valor |
|---|---|
| Estado | Aceptada; sustituida en parte por ADR-0126 |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#23 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-045, ALC-046, ALC-048, ALC-050, ALC-051, ALC-053, ALC-054 |

## Contexto
El borrador (§13) proponía cinco versiones (v0 a v4): estructura y ciclo manual, MCP mínimo, una UI de solo lectura, varios repositorios y, al final, búsqueda híbrida, permisos y *webhooks*. Las decisiones posteriores dejan ese roadmap desfasado: la web es de lectura y escritura (ADR-0002), hay un servicio central con API y un proceso MCP que es solo un adaptador (ADR-0067), las propuestas están en v1 (ADR-0009) y la sincronización por sondeo es la definitiva (ADR-0108). Toda la especificación usa «v1» con el sentido de «primera versión del producto»: los requisitos llevan `Versión = v1`, salvo la búsqueda híbrida (`Futuro`), y más de cien ADR hablan de «en v1» o «fuera de v1». El comentario del propietario en Gitea \#23 (histórico) pide reordenar el roadmap según Gitea \#24 (histórico) y Gitea \#20 (histórico).

## Opciones consideradas
1. **v0 incluida en v1**: un subconjunto de requisitos pasa a `v0`, una primera entrega usable. El resto sigue en `v1`, que es el producto completo. Lo que está fuera de v1 o es `Futuro` no tiene versión comprometida.
2. **Solo v1, con hitos internos**: la columna Versión no cambia; v1 se divide en hitos de desarrollo con criterios de aceptación, que no son versiones.
3. **Reparto en v0 a v4**, como el borrador: repartir los requisitos entre varias versiones y reinterpretar «v1» en los ADR.

## Criterios de evaluación

| Criterio | 1. v0 ⊂ v1 | 2. Solo v1 | 3. v0–v4 |
|---|---|---|---|
| Primera entrega usable con contenido real | Sí, v0 | Solo al final de v1 | Sí |
| Sentido de «v1» en los ADR | Se conserva | Se conserva | Cambia: exige ADR que sustituyan |
| Cambios en la especificación | Versión de los requisitos de v0 | Ninguno | Versión de casi todos los requisitos |
| Verificable por versión (ALC-051) | Sí | Solo por hito, sin valor normativo | Sí |

## Decisión
Se adopta la **opción 1**, elegida por el propietario. Hay dos versiones comprometidas: **v0**, una primera entrega usable con contenido real, y **v1**, el producto completo, que incluye todo lo de v0. Los requisitos `Futuro` y lo que figura «fuera de alcance en v1» no tienen versión: se planifican con una issue y una PR que les asigna una cuando se cumple su condición (por ejemplo, el umbral de SRCH-028).

## Consecuencias
- **Positivas:** el propietario puede usar el sistema con su contenido real antes de terminar v1. Los ADR no cambian de sentido.
- **Negativas / costes asumidos:** v0 no es un producto cerrado: le faltan funciones que la especificación da por supuestas en v1 (ALC-048). Un requisito de v0 puede citar uno de v1.
- **Impacto en otras secciones o issues:** §15, columna Versión de los requisitos y Anexo B (ADR-0115), §2.4.
