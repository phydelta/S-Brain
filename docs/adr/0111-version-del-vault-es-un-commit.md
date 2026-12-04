# ADR-0111 — La versión de un vault es el commit del clon; una versión que el sistema no conoce se trata como superada

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#17 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SYNC-001 a SYNC-004 |

## Contexto
MCP-013 exige que las lecturas devuelvan la `version` del vault como texto opaco y que las escrituras la reciban como `base`, y deja a Gitea \#17 (histórico) qué contiene. La web hace lo mismo al guardar (UI-039). Con la versión base, el sistema decide qué ficheros han cambiado desde que se preparó una escritura (ADR-0110). Al reaplicar commits sin publicar (ADR-0109), sus identificadores cambian. NFR-035 ya pide tratar como desfasadas las referencias a commits que dejan de existir tras restaurar el estado.

## Opciones consideradas
1. **Commit**: la versión es el identificador del commit del clon en el momento de la lectura. Los cambios desde la base se calculan con git.
2. **Hash por fichero**: la versión es un mapa de rutas a hashes del contenido leído.
3. **Contador propio** por vault, guardado en la base del estado.

## Criterios de evaluación

| Criterio | 1. Commit | 2. Hash por fichero | 3. Contador |
|---|---|---|---|
| Tamaño | 40 caracteres | Crece con lo leído | Pequeño |
| Detecta cambios externos | Sí, con git | Sí | No, sin recalcularlo contra git |
| Sobrevive a la reaplicación de commits | Con una tabla de correspondencias | Sí | Sí |
| Estado adicional | Correspondencias de los commits reescritos | Ninguno | El contador y su relación con git |

## Decisión
Se adopta la **opción 1**. La versión de un vault es el commit del clon de su repositorio en el momento de la lectura. El sistema guarda la correspondencia entre cada commit que reescribe al reaplicar y el commit nuevo, y la usa para traducir las bases. Una base que no está en la historia del clon ni en esas correspondencias se trata como si hubieran cambiado todos los ficheros de la escritura.

## Consecuencias
- **Positivas:** detección exacta y barata con git, también de los cambios externos. Las versiones se pueden contrastar con Gitea.
- **Negativas / costes asumidos:** la versión cambia en todos los vaults de un repositorio aunque el commit solo toque uno. No afecta a la detección, que es por fichero. Una base olvidada provoca un conflicto que puede no ser real, pero nunca pierde nada.
- **Impacto en otras secciones o issues:** MCP-013, ING-026, UI-039, PERM-013, NFR-035.
