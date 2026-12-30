# Estilo de la web: tinta y marcador

Paleta, tipografía y reglas de uso del rediseño de la web (ADR-0124, UI-074). La web lo aplica con una paleta y una tipografía, que son variantes de tema de Ph4Blazor (`wwwroot/theme/` en `src/SBrain.Service`); las medidas y la disposición llegan con las demás issues de la v1.1.

La idea: la página es papel, lo escrito es tinta y lo que pide atención se subraya con marcador. No hay más colores, salvo rojo, ocre y verde para el estado.

## Color

Los colores se definen como variables de Bootstrap en una variante de tema. Las que Bootstrap no tiene llevan el prefijo `--sb-`. Ningún componente escribe un color directamente. Una prueba compara esta tabla con la paleta.

| Nombre | Variable | Claro | Oscuro | Uso |
|---|---|---|---|---|
| Papel | `--bs-body-bg` | `#ffffff` | `#14151c` | Fondo de lectura |
| Margen | `--bs-tertiary-bg` | `#f6f6f3` | `#1c1d27` | Navegación, código y página al lado |
| Margen intenso | `--bs-secondary-bg` | `#ebebe6` | `#282a37` | Elemento bajo el puntero |
| Tinta | `--bs-body-color` | `#1c1d29` | `#e4e4e8` | Texto |
| Tinta fuerte | `--bs-emphasis-color` | `#0d0e16` | `#ffffff` | Títulos |
| Tinta suave | `--bs-secondary-color` | `#5a5c69` | `#a4a6b4` | Datos secundarios y borde de los campos |
| Línea | `--bs-border-color` | `#dededa` | `#333543` | Separadores decorativos |
| Ultramar | `--bs-primary`, `--bs-link-color` | `#2a3bcf` | `#aab4ff` | Enlaces y acción principal |
| Ultramar activo | `--bs-link-hover-color` | `#1b2896` | `#cdd3ff` | Enlace bajo el puntero |
| Sobre ultramar | `--sb-on-primary` | `#ffffff` | `#14151c` | Texto de la acción principal |
| Marcador | `--sb-mark` | `#ffe24d` | `#ffe24d` | Posición actual, coincidencias y pendiente |
| Sobre marcador | `--sb-on-mark` | `#1c1d29` | `#1c1d29` | Texto sobre marcador |
| Portada | `--sb-cover` | `#2a3bcf` | `#1f2b99` | Fondo de la cabecera de la portada |
| Sobre portada | `--sb-on-cover` | `#ffffff` | `#ffffff` | Título de la portada |
| Sobre portada, suave | `--sb-cover-soft` | `#d5daff` | `#c9d0ff` | Texto secundario de la portada |
| Error | `--bs-danger-text-emphasis` | `#a01f18` | `#ffada6` | Errores y referencias rotas |
| Aviso | `--bs-warning-text-emphasis` | `#7a4f00` | `#f2c766` | Avisos |
| Correcto | `--bs-success-text-emphasis` | `#1d6540` | `#8fd6ae` | Confirmaciones |

### Contraste

Calculado con la fórmula de las WCAG 2.2. En los textos, el valor es el peor de los tres fondos (papel, margen y margen intenso). El mínimo para texto normal es 4,5:1.

| Pareja | Claro | Oscuro |
|---|---|---|
| Tinta sobre el fondo | 13,97 | 11,22 |
| Tinta suave sobre el fondo | 5,54 | 5,89 |
| Ultramar sobre el fondo | 6,69 | 7,23 |
| Error sobre el fondo | 6,49 | 7,98 |
| Aviso sobre el fondo | 5,96 | 8,90 |
| Correcto sobre el fondo | 5,88 | 8,40 |
| Texto de la acción principal | 8,00 | 9,26 |
| Texto sobre marcador | 12,92 | 12,92 |
| Texto secundario de la portada | 5,83 | 7,48 |

Hay dos parejas que no llegan a 3:1 y limitan su uso:

- **Marcador sobre papel, tema claro (1,29:1).** El fondo amarillo no basta para señalar nada por sí solo. La posición actual lleva además negrita y `aria-current`, y lo pendiente lleva texto o número.
- **Línea sobre papel (1,35:1 en claro y 1,50:1 en oscuro).** Solo sirve de separador. El borde de un campo de formulario, que hace falta para reconocerlo, usa tinta suave.

### Reglas

- El marcador solo se usa para la página actual, la sección visible, las coincidencias de búsqueda y lo pendiente. En la portada, cuyo fondo es ultramar, se usa además en el botón de seguir leyendo y en el foco.
- Rojo, ocre y verde solo indican estado, siempre con texto o icono.
- La información usa ultramar. Los fondos y bordes suaves de avisos y etiquetas mezclan su color con el papel.
- En los grafos, los tipos y las carpetas se distinguen por la forma y tres colores: ultramar, tinta y tinta suave.
- El foco del teclado es un contorno de 2 px en ultramar, separado 2 px; en la portada, en marcador.
- Los diagramas usan los colores del tema activo.

## Tipografía

El contenido del vault va en **Literata** y lo que pone la aplicación, en **Inter**. Las tablas y las citas del contenido también van en Inter, porque se leen mejor en tamaño pequeño. Así se distinguen contenido e interfaz sin recuadros. Las dos las sirve el propio servicio (SEC-037).

| Uso | Fuente | Tamaño | Interlínea |
|---|---|---|---|
| Título de página | Literata 600 | De 32 a 46 px, según el ancho | 1,08 |
| Resumen | Literata 400 | 19 px | 1,5 |
| Texto de la página | Literata 400 | 18 px | 1,72 |
| Encabezado de nivel 2 | Literata 600 | 25 px | 1,25 |
| Encabezado de nivel 3 | Literata 600 | 20 px | 1,25 |
| Interfaz, tablas y citas | Inter de 400 a 600 | 15 px; nunca menos de 12 px | 1,5 |
| Código y editor | Monoespaciada del sistema | 14 a 15 px | 1,6 |

Los tamaños se escriben en `rem`, para respetar el del navegador. El énfasis necesita Literata cursiva, que Ph4Blazor 3.0.0 no incluye.

## Medidas

- Columna de lectura: todo el ancho del área de contenido, sin máximo ni márgenes laterales añadidos.
- Índice de la página: 13,5 rem, al lado de la columna si el contenido mide 59 rem o más; si no, plegado antes del texto.
- Página al lado: de 22 a 30 rem, solo si el contenido mide 900 px o más.
- Navegación lateral: 276 px. Por debajo de 992 px de ventana, panel que se abre con un botón.
- Zona táctil de las entradas de navegación por debajo de 992 px: 44 px de alto como mínimo.
- Con `prefers-reduced-motion`, sin transiciones.
