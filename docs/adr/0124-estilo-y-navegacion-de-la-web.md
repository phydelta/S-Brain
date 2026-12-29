# ADR-0124 — Estilo «tinta y marcador» y navegación centrada en el contenido

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-12-29 |
| Decisor | phydelta |
| Issue | #96 |
| Sustituye a | — |
| Requisitos derivados | UI-058 a UI-076 |

## Contexto

La web de v1 cumple sus requisitos, pero presenta el contenido y sus metadatos con el mismo peso, usa el aspecto por defecto del tema Bootstrap y obliga a pasar por el catálogo o la búsqueda para ir de una página a otra. El propietario pidió en #96 centrar la web en el contenido, mejorar la navegación entre páginas y darle un estilo propio, sin dejar Bootstrap ni Ph4Blazor (ADR-0119). La propuesta se iteró sobre una maqueta navegable, que el propietario aceptó el 2026-12-28.

Restricciones que se mantienen: sin recursos externos (SEC-037), la política de seguridad de contenidos (SEC-038), la lectura desde 360 px (UI-005) y el aviso de HTTP sin cifrar en todas las páginas (SEC-003).

## Opciones consideradas

Estilo y disposición:

1. **Tema Bootstrap por defecto**, con la disposición de v1.
2. **Estilo propio sobre variables de Bootstrap**, con el contenido en el centro y los metadatos en segundo plano.
3. **Sistema de diseño propio**, sin Bootstrap.

Avisos de la instalación:

- **a. Barra fija** con todos los avisos, como en v1 (UI-003).
- **b. Campana con contador**, y barra solo para lo que impide trabajar o publicar.
- **c. Solo campana.**

## Criterios de evaluación

| Criterio | 1. Por defecto | 2. Estilo propio sobre Bootstrap | 3. Sistema propio |
|---|---|---|---|
| Contenido por delante de los metadatos | No | Sí | Sí |
| Compatible con los componentes de Ph4Blazor | Sí | Sí | No |
| Coste de mantenimiento | Nulo | Bajo: variables y pocas reglas | Alto |
| Identidad propia | No | Sí | Sí |

| Criterio | a. Barra | b. Campana y barra | c. Solo campana |
|---|---|---|---|
| Un problema que impide trabajar se ve sin buscarlo | Sí | Sí | No |
| Los avisos menores no quitan sitio a la lectura | No | Sí | Sí |
| Cumple SEC-003 | Sí | Sí, si el aviso de HTTP va en la barra | No |

## Decisión

Se adoptan la **opción 2** y la **opción b**:

1. **Estilo «tinta y marcador»:** fondo de papel, texto en tinta, enlaces y acciones en azul ultramar, y amarillo de marcador solo para la posición actual, las coincidencias y lo pendiente. Literata para el contenido e Inter para la interfaz. Temas claro y oscuro. Los valores y las reglas de uso están en [`docs/estilo-web.md`](../estilo-web.md).
2. **Lectura:** título, resumen y una línea de datos; después, el contenido; y al final, fuentes, conexiones y ficha con el resto de metadatos.
3. **Navegación:** cinco entradas de menú, árbol de páginas, vistas recientes, buscador rápido, vista previa de enlaces, página al lado y mapa de conexiones.
4. **Avisos:** campana con contador en todas las vistas. La barra queda para lo que impide trabajar o publicar y para el aviso de HTTP sin cifrar, que exige SEC-003.
5. **Se conservan** la agrupación de las referencias entrantes (UI-020) y la ampliación del grafo local a 2 saltos (UI-027, ADR-0089), que la maqueta no dibujaba.
6. **Versión:** los requisitos quedan como `Futuro` (ADR-0114, ALC-054). No cambian lo exigido en v0 ni en v1.

## Consecuencias

- **Positivas:** se lee y se navega mejor sin cambiar de librería de componentes. El estilo se concentra en variables de Bootstrap.
- **Negativas / costes asumidos:** hay que mantener dos temas con su contraste. UI-003 convive con su sucesor hasta que el rediseño tenga versión. Los wireframes D.1 a D.3 dejan de servir de referencia cuando se implemente.
- **Impacto en otras secciones o issues:** §8.3.7, §15.1, Anexo B y Anexo D. Peticiones previstas a Ph4Blazor: Literata cursiva, y `LinkPreview` en pantallas táctiles y con acciones dentro del panel. Se crean con las issues de implementación.

## Notas

- El contenido nuevo que exploró la maqueta (vídeo, audio, guías con órdenes y diagramas de red) no forma parte de esta decisión. Tendrá sus propios ADR.
- ADR-0126 asigna a estos requisitos la versión v1.1.
