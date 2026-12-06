# ADR-0121 — La web dibuja Mermaid con el componente de Ph4Blazor y filtra la configuración de cada bloque

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-12-06 |
| Decisor | phydelta |
| Issue | #42 |
| Sustituye a | ADR-0120 |
| Requisitos derivados | SEC-038 (se retira la excepción); DIAG-016 (nota nueva); DIAG-008 (nota nueva); relacionado con DIAG-015, DIAG-017, DIAG-018, DIAG-019 y SEC-037 |

## Contexto

ADR-0120 dio una política de seguridad de contenidos propia al documento aislado `/mermaid/render.html`, que dibujaba los diagramas dentro de un `iframe` y devolvía una imagen. Aun con esa política, el dibujo no funcionó en la demo de #42 y quedó aplazado al componente de diagramas que preparaba Ph4Blazor (PR #60).

Ph4Blazor 1.1.0 publica `Phydelta.Ph4Blazor.Integrations.Diagrams`. Su componente `MermaidDiagram`:

- Trae Mermaid 12.4.1 dentro del paquete, la misma versión que fija `Engine/package.json`, sin CDN.
- Se ejecuta en la página, con `securityLevel: 'strict'`.
- Sigue el tema claro u oscuro.
- Expone título y descripción accesibles y admite zoom con `ZoomPanViewer`.
- Funciona con una política sin elementos `<style>` en línea: los estilos que inserta Mermaid pasan a hojas adoptadas (CSSOM).

ADR-0120 había descartado el render en la propia página (su opción 3) porque necesitaba `<style>` en línea. El componente elimina esa necesidad.

El componente no admite configuración de Mermaid. No aplica la lista `secure` ni `htmlLabels: false` de `Engine/config.mjs`. Por tanto, una directiva `%%{init: …}%%` o la clave `config` del frontmatter de un bloque podrían cambiar `htmlLabels`, `dompurifyConfig`, `themeCSS` o `fontFamily`. DIAG-016 exige que la configuración escrita dentro de un bloque **NO DEBA** poder relajar el render.

## Opciones consideradas

1. **Mantener el documento aislado (ADR-0120)** y seguir depurando su carga.
2. **Componente de Ph4Blazor en la página, con un filtro en S-Brain:** antes de pasar el bloque al componente, la web quita las directivas `%%{…}%%` y del frontmatter conserva solo `title`. Se retiran el `iframe`, `render.html` y su política propia.
3. **Esperar a que Ph4Blazor admita la configuración segura** y, mientras tanto, mostrar la fuente de los diagramas.

## Criterios de evaluación

| Criterio | 1. Documento aislado | 2. Componente + filtro | 3. Esperar |
|---|---|---|---|
| Diagramas visibles ya | No (falla en la demo) | Sí | No |
| Aislamiento del código del diagrama respecto a la sesión | Sí | No: Mermaid corre en la página, con `strict` y sin configuración del bloque | — |
| Política de seguridad de contenidos | Excepción para una ruta | Una sola política, sin excepciones (ADR-0094) | Sin cambios |
| Mantenimiento | Código propio de iframe, mensajes y copia de Mermaid en el build | Componente común de Ph4Blazor y un filtro pequeño y probado | — |
| Tema, accesibilidad y zoom | Propios | Del componente | — |

## Decisión

Se adopta la **opción 2**:

- La web dibuja cada bloque Mermaid con `MermaidDiagram` de `Phydelta.Ph4Blazor.Integrations.Diagrams`, en su posición del documento. Usa el título y la descripción que calcula el núcleo (DIAG-018) y el zoom del componente (DIAG-019). No muestra la barra de exportación, que incluye PNG.
- Antes de dárselo al componente, S-Brain filtra el bloque:
  - Elimina toda directiva `%%{…}%%`, también si no está cerrada.
  - Sustituye el frontmatter por uno que solo conserva `title`.
  - El resto del texto no cambia. El validador del núcleo sigue validando el bloque original con la configuración de `Engine/config.mjs` (DIAG-014).
- Si el núcleo ya sabe que el bloque no es válido, o el componente no lo puede dibujar, la web muestra la fuente y el motivo (DIAG-017).
- Se retiran el documento aislado (`/mermaid/render.html`, `host.js`, `render.mjs` de la web), la copia de Mermaid que generaba el build del servicio y la política propia de ADR-0120. Todas las respuestas de la web llevan la política general de SEC-038 tal como la precisa ADR-0094.
- La versión de Mermaid que trae el paquete **DEBE** coincidir con la que fija `Engine/package.json` (DIAG-008). Una prueba lo comprueba, y actualizar uno sin el otro es un defecto.
- Se pide a Ph4Blazor que el componente admita la configuración segura (lista `secure`, `htmlLabels`, `maxTextSize`): Ph4Blazor#137. Cuando la admita, el filtro podrá retirarse con un ADR o una nota, sin cambiar DIAG-016.

## Consecuencias

- **Positivas:**
  - Los diagramas se dibujan intercalados y siguen el tema, sin excepciones en la política de seguridad de contenidos.
  - Desaparecen el `iframe`, el protocolo de mensajes y la copia de Mermaid en el build del servicio.
- **Negativas / costes asumidos:**
  - Mermaid se ejecuta en la página que tiene la sesión del propietario. El riesgo queda acotado por `securityLevel: 'strict'`, el filtro de configuración y la política general (scripts, imágenes, fuentes y conexiones solo del propio origen).
  - Los estilos que genera Mermaid se aplican como hojas adoptadas, a las que no alcanza `style-src`. Un bloque malicioso podría, como mucho, alterar la presentación de la página, sin cargar ni enviar nada fuera del origen.
  - S-Brain depende del calendario de Ph4Blazor para actualizar Mermaid a la par que el validador.
- **Impacto en otras secciones o issues:**
  - SEC-038: se retira la excepción de `/mermaid/render.html`.
  - DIAG-016 y DIAG-008: notas sobre el filtro y la versión del paquete.
  - #42: implementación y pruebas.
  - Ph4Blazor#137: petición de configuración segura del componente.
  - ADR-0120 pasa a `Sustituida por ADR-0121`.

## Notas

- El núcleo conserva `Engine/render.mjs` y sus pruebas (#20). Ya no lo usa la web.
