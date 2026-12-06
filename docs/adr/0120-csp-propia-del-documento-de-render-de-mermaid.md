# ADR-0120 — El documento aislado de render de Mermaid tiene su propia política de seguridad de contenidos

| Campo | Valor |
|---|---|
| Estado | Sustituida por ADR-0121 |
| Fecha | 2026-12-06 |
| Decisor | phydelta |
| Issue | #42 |
| Sustituye a | ADR-0094 |
| Requisitos derivados | SEC-038 (nota nueva); relacionado con DIAG-015, DIAG-016 y SEC-037 |

## Contexto

La web dibuja los diagramas Mermaid en el navegador dentro de un documento aislado del propio origen, `/mermaid/render.html`, cargado en un `iframe` oculto. La página principal le envía el código del diagrama por `postMessage`, y el documento devuelve el SVG, que la página muestra como imagen `data:` (`<img>`), donde no se ejecuta nada. Así Mermaid y el código del diagrama nunca se ejecutan en la página que tiene la sesión del propietario (DIAG-016).

SEC-038, con la precisión de ADR-0094, exige que **todas** las respuestas de la web lleven `frame-ancestors 'none'` y no admitan elementos `<style>` en línea. El servicio aplica esa política también a `render.html`:

- Con `frame-ancestors 'none'`, el navegador no carga `render.html` dentro del `iframe` de la propia web. El documento nunca responde y cada diagrama acaba en «El render del diagrama ha tardado demasiado» (detectado en la demo de #42; el defecto ya existía en v0).
- Mermaid inserta elementos `<style>` en el SVG mientras lo dibuja y mide el texto. Una política sin estilos en línea los bloquea dentro del documento de render.

ADR-0119 exige un ADR sucesor de ADR-0094 y un cambio de SEC-038 para relajar la política.

## Opciones consideradas

1. **Excepción acotada al documento de render:** solo `/mermaid/render.html` lleva una política propia que admite ser incrustado por el propio origen y estilos en línea, sin conexiones ni recursos externos. El resto de respuestas mantiene la política de ADR-0094.
2. **Render en el servidor:** el servicio dibuja el SVG con el motor de Node.js y un navegador sin interfaz, y lo sirve ya hecho. Sin `iframe` ni excepción.
3. **Render en la propia página:** Mermaid se ejecuta en la página principal.

## Criterios de evaluación

| Criterio | 1. Excepción acotada | 2. Render en el servidor | 3. En la página |
|---|---|---|---|
| Aislamiento del código del diagrama respecto a la sesión | Se mantiene (documento aparte, sin conexiones) | Máximo | Se pierde |
| Política de la página principal | Sin cambios | Sin cambios | Necesitaría `<style>` en línea |
| Coste y peso | Bajo: cabecera propia en una ruta | Alto: navegador sin interfaz en la imagen y rediseño | Bajo |
| Riesgo añadido | Estilos en línea en un documento sin datos, sin conexiones y solo incrustable por el propio origen | Ninguno en el navegador | Mayor |

## Decisión

Se adopta la **opción 1**. Se mantiene íntegra la decisión de ADR-0094 para todas las respuestas de la web, con una única excepción:

- La respuesta de `/mermaid/render.html` (en cualquier URL con huella o versión que la sirva) lleva su propia política, que **sustituye** a la general en esa respuesta: `default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'none'; base-uri 'none'; form-action 'none'; object-src 'none'; frame-ancestors 'self'`, además de `X-Content-Type-Options: nosniff`.
- El documento sigue sin datos propios: solo recibe el código del diagrama por `postMessage`, comprueba el origen del mensaje, responde solo al origen de la web y no puede conectar con nada (`connect-src 'none'`).
- Los scripts de ese documento (`render.mjs` y la copia de Mermaid) siguen siendo del propio origen; no se admiten scripts en línea.
- La configuración de seguridad de Mermaid (`securityLevel: 'strict'`, `htmlLabels: false`) no cambia (DIAG-016).
- Ninguna otra ruta puede usar esta excepción.

## Consecuencias

- **Positivas:** los diagramas se dibujan en el navegador sin relajar la política de la página que tiene la sesión. La excepción es comprobable con una prueba de cabeceras.
- **Negativas / costes asumidos:** dentro del documento de render se aplican estilos en línea. Su efecto queda limitado a la presentación del SVG que se devuelve, que la página muestra como imagen, donde no se ejecuta nada.
- **Impacto en otras secciones o issues:**
  - SEC-038: nota con la excepción.
  - #42 implementa la cabecera propia y su prueba.
  - ADR-0094 pasa a `Sustituida por ADR-0120`; su decisión sigue vigente para el resto de respuestas a través de este ADR.

## Notas

- El documento de render ya declaraba una política equivalente en `<meta http-equiv>`, pero el navegador aplica a la vez la cabecera y la `<meta>`, y `frame-ancestors` no puede fijarse en `<meta>`: la cabecera es la que decide.
