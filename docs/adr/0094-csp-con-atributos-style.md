# ADR-0094 — La política de seguridad de contenidos admite atributos `style`, pero no elementos `<style>` ni scripts en línea

| Campo | Valor |
|---|---|
| Estado | Sustituida por ADR-0120 |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-038 |

## Contexto
SEC-038 (ADR-0076) exige una política de seguridad de contenidos que solo admita estilos del propio origen. Con `style-src 'self'`, el navegador también bloquea los atributos `style` de los elementos. En el servidor interactivo (ADR-0085), Blazor actualiza la página y fija esos atributos con `setAttribute`, así que cualquier componente que calcule un estilo (un ancho, una posición, un tamaño elegido por el usuario) deja de verse bien. Las bibliotecas de componentes para Blazor los usan de forma habitual. El riesgo que cubre la restricción es el CSS inyectado desde el contenido, y ese contenido ya pasa por el saneado de SEC-036, que no conserva atributos `style`; además, las imágenes y las conexiones solo pueden ir al propio origen, así que un estilo no puede cargar nada de fuera.

## Opciones consideradas
1. **Admitir solo atributos `style`**: `style-src 'self'; style-src-attr 'unsafe-inline'`. Las hojas y los elementos `<style>` siguen limitados al propio origen.
2. **Prohibir todo estilo en línea**: ningún componente usa atributos `style`; los estilos dinámicos se aplican desde JavaScript del propio origen o con clases.
3. **Admitir cualquier estilo en línea**: `style-src 'self' 'unsafe-inline'`.

## Criterios de evaluación

| Criterio | 1. Atributos `style` | 2. Nada en línea | 3. Todo en línea |
|---|---|---|---|
| Compatible con Blazor y con bibliotecas de componentes | Sí | No: hay que reescribir o evitar componentes | Sí |
| Riesgo añadido | Bajo: el contenido no lleva `style` (SEC-036) y no se cargan recursos externos | Ninguno | Mayor: admite `<style>` inyectado |
| Coste | Nulo | Alto | Nulo |

## Decisión
Se adopta la **opción 1**. La política admite atributos `style` en línea y nada más: ni elementos `<style>` en línea ni scripts en línea, salvo los que exija Blazor o el tema, con *nonce* o hash. El saneado del markdown no conserva atributos `style`.

## Consecuencias
- **Positivas:** se pueden usar componentes de Blazor sin cambiarlos; las restricciones que importan (scripts, recursos externos, marcos) se mantienen.
- **Negativas / costes asumidos:** un atributo `style` que lograra pasar el saneado se aplicaría; su efecto queda limitado a la presentación, porque no puede cargar recursos de fuera.
- **Impacto en otras secciones o issues:** SEC-038 (redacción precisada), SEC-036 (sin atributos `style` en el contenido).
