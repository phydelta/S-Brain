# ADR-0028 — Mermaid es el único motor de diagramas en v1, validado con su parser oficial

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#9 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DIAG-001, DIAG-008 a DIAG-014 |

## Contexto
El borrador (§6.2, §12) dejaba abierto el lenguaje de diagramación como código: Mermaid como principal y, quizá, D2 para red e infraestructura. PlantUML aparecía como tercera opción.

Los diagramas son texto versionado en git (ALC-001) y la web los muestra renderizados (ALC-005). Toda escritura se valida (ALC-026), y la validación tiene que usar el mismo parser que renderiza en la web (DEP-008). La prueba de concepto de ADR-0013 mostró que validar Mermaid con su parser oficial exige un auxiliar Node con DOM emulado (jsdom), porque en .NET no hay alternativa fiable. Cada motor adicional añade su propio auxiliar (DEP-006, DEP-007), su versión fijada y su integración en la web.

La sintaxis de Mermaid cambia entre versiones: un diagrama válido en una versión puede dejar de serlo en otra. Validar con una versión y renderizar con otra rompe DEP-008.

## Opciones consideradas
1. **Solo Mermaid** en v1.
2. **Mermaid + D2**: D2 para diagramas de red e infraestructura.
3. **Mermaid + PlantUML**: PlantUML para UML.

Sobre qué significa que un bloque Mermaid es válido:
- **a.** Lo acepta `mermaid.parse()`, sin calcular la disposición ni dibujar.
- **b.** Se renderiza completo a SVG en un navegador sin interfaz en el servidor.

## Criterios de evaluación

| Criterio | 1. Solo Mermaid | 2. Mermaid + D2 | 3. Mermaid + PlantUML |
|---|---|---|---|
| Auxiliares en otro runtime | Uno (Node) | Dos (Node y Go, o WASM) | Dos (Node y Java o un servidor de render) |
| Cobertura de casos (flujos, secuencia, ER, estados, clases, arquitectura) | Suficiente; red compleja algo limitada | La mejor para red e infraestructura | La mejor para UML |
| Facilidad para que un agente lo escriba | La mayor | Media | Media |
| Render en el navegador | mermaid.js, directo | WASM, a integrar | Servidor de render |
| Coste de ampliar después | Bajo: un valor nuevo de `engine`, sin migración (FM-024) | — | — |

| Criterio | a. `mermaid.parse()` | b. Render completo |
|---|---|---|
| Coste por diagrama | Milisegundos (3–123 ms en la prueba de ADR-0013) | Segundos, con un navegador sin interfaz en el servidor |
| Despliegue | Node + jsdom | Node + Chromium |
| Errores que detecta | Sintaxis y tipo de diagrama | También fallos de disposición, que son raros |

## Decisión
- En v1 el único motor de diagramas es **Mermaid** (opción 1). D2 y PlantUML quedan fuera de v1. Añadir un motor después es un valor nuevo de `engine` y un ADR, sin migración.
- Un bloque Mermaid es válido si lo acepta **`mermaid.parse()`** (opción a) de la versión fijada, con la misma configuración que la web.
- Cada versión del sistema fija **una única versión exacta** de Mermaid, la misma para el validador y para la web. Al cambiarla se revalidan todos los bloques, y los que dejan de ser válidos aparecen como estado calculado, sin modificarlos.
- El validador es un auxiliar Node persistente, detrás de una interfaz .NET (DEP-007), con límites de tamaño y de tiempo por bloque. Si no está disponible, la escritura se rechaza: nunca se acepta un bloque sin validar.

## Consecuencias
- **Positivas:** un solo auxiliar y una sola librería de render. Es el formato que mejor escriben los agentes. La validación es barata y se puede hacer en cada escritura.
- **Negativas / costes asumidos:**
  - Los diagramas de red o infraestructura complejos quedan más limitados que con D2.
  - Un bloque que `parse()` acepta puede, en casos raros, fallar al dibujarse. La web lo muestra como error (DIAG-017).
  - Actualizar Mermaid puede dejar inválidos diagramas existentes, que hay que corregir a mano.
  - Si el auxiliar Node cae, no se pueden guardar páginas con bloques Mermaid hasta que vuelva.
- **Impacto en otras secciones o issues:** Gitea \#13 (histórico) (lint de diagramas), Gitea \#15 (histórico) (errores de validación por MCP), Gitea \#19 (histórico) (texto de los diagramas en la búsqueda), Gitea \#20 (histórico) (render, vista previa y seguridad), Gitea \#21 (histórico) (límites de tamaño y tiempo), Gitea \#22 (histórico) (Node en el despliegue), Gitea \#24 (histórico) (dónde vive el auxiliar).

## Notas
- La versión de Mermaid usada en la prueba de concepto de ADR-0013 fue la 12.3.0. La versión concreta se fija al iniciar el desarrollo.
- `mermaid.parse()` devuelve el tipo de diagrama reconocido, que se usa como estado calculado (ADR-0030).
