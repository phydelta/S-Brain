# ADR-0022 — Esquema de frontmatter cerrado, con un mapa `extra` libre

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#6 (histórico) |
| Sustituye a | — |
| Requisitos derivados | FM-003, FM-004 |

## Contexto
El borrador pide un frontmatter "obligatorio y validado (no libre)" (§5, principio de "formato disciplinado", §2). La issue Gitea \#6 (histórico) pregunta qué hacer con las claves que el esquema no conoce: rechazarlas, avisar o conservarlas.

Hay que tener en cuenta:
- Una errata en una clave (`tgas:` en lugar de `tags:`) pasa desapercibida si el esquema la acepta.
- El contenido debe poder editarse fuera del sistema (ALC-012), y herramientas como Obsidian añaden sus propias claves.
- El propietario puede querer guardar datos propios que el sistema no necesita entender, como la fecha original de una nota importada (ADR-0020).

## Opciones consideradas
1. **Rechazar, con un mapa `extra` libre**: el esquema es cerrado, pero la clave `extra` admite un mapa con cualquier contenido, que el sistema conserva sin interpretar.
2. **Rechazar siempre**: esquema cerrado sin escape.
3. **Conservar sin validar**: las claves desconocidas se guardan tal cual y se ignoran.

## Criterios de evaluación

| Criterio | 1. Cerrado con `extra` | 2. Cerrado | 3. Abierto |
|---|---|---|---|
| Detecta erratas en las claves | Sí | Sí | No |
| Admite datos propios del propietario | Sí, dentro de `extra` | No, sin ampliar el esquema | Sí |
| Compatibilidad con claves de otras herramientas | Moviéndolas a `extra` | No | Total |
| Riesgo de que una clave libre choque con una futura del esquema | Ninguno | Ninguno | Alto |

## Decisión
El esquema del frontmatter es **cerrado**: el sistema rechaza al escribir cualquier clave que no defina el esquema para el tipo de la página. La clave opcional **`extra`** admite un mapa con contenido libre, que el sistema **conserva sin validar ni interpretar**. Las claves desconocidas que lleguen por edición externa son un hallazgo del lint, y no impiden consultar la página.

## Consecuencias
- **Positivas:** las erratas se detectan. Las claves futuras del esquema no chocan con datos del propietario. Queda una vía para datos propios.
- **Negativas / costes asumidos:** las claves que añadan otras herramientas, como Obsidian, se señalan hasta que se muevan a `extra`.
- **Impacto en otras secciones o issues:** Gitea \#13 (histórico) (hallazgo "clave desconocida"), Gitea \#20 (histórico) (el editor de la web solo ofrece claves válidas), Gitea \#10 (histórico) (las reglas del vault pueden documentar convenciones dentro de `extra`).
