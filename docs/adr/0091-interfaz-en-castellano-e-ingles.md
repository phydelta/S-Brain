# ADR-0091 — La interfaz de la web está en castellano y en inglés

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-007 a UI-009 |

## Contexto
El contenido puede estar en castellano o en inglés, por vault y por página (ADR-0008, ALC-032). La interfaz (menús, botones, mensajes) es otra cosa: su idioma no depende del contenido. Las reglas comunes ya se generan en los dos idiomas (SCH-007). El propietario quiere la interfaz **en castellano y en inglés** desde v1.

## Opciones consideradas
1. **Castellano e inglés**, con selector y los textos en recursos.
2. **Solo castellano**, con los textos en recursos para traducir después.
3. **Solo castellano**, sin preparar.

## Criterios de evaluación

| Criterio | 1. Dos idiomas | 2. Castellano preparado | 3. Castellano |
|---|---|---|---|
| Coste en v1 | Traducir y probar dos idiomas | Bajo | El más bajo |
| Añadir un idioma después | Fácil | Fácil | Rehacer |
| Coherencia con el contenido bilingüe | Total | Parcial | Parcial |

## Decisión
Se adopta la **opción 1**. La interfaz está en **castellano e inglés**. El idioma inicial es el preferido del navegador, si es uno de los dos; si no, el castellano. El propietario puede cambiarlo, y el cambio se recuerda. Todos los textos de la interfaz, fechas y números siguen el idioma elegido, y salen de recursos, no del código. El contenido se muestra siempre en su propio idioma, marcado como tal para el navegador y los lectores de pantalla.

## Consecuencias
- **Positivas:** coherente con un sistema bilingüe. Añadir otro idioma solo exige traducir los recursos.
- **Negativas / costes asumidos:** cada texto nuevo de la interfaz se escribe dos veces, y las pruebas cubren los dos idiomas.
- **Impacto en otras secciones o issues:** los mensajes de error que llegan del núcleo (validación, lint) tienen que poder mostrarse en el idioma de la interfaz; §13 (Gitea \#21 (histórico)).
