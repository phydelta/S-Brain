# ADR-0098 — Ante un fallo, el servicio degrada solo la parte afectada; con poco disco deja de escribir y sigue leyendo

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-023 a NFR-029 |

## Contexto
El servicio es único y sin alta disponibilidad (ARQ-012). Ya están decididos varios comportamientos ante fallos: un repositorio inaccesible no bloquea a los demás (REPO-013), sin validador no se escriben páginas con Mermaid (DIAG-011), un índice ilegible se reconstruye (SRCH-020, SRCH-022) y los derivados de `.kb/` son reconstruibles (ARQ-008). Faltan el disco lleno, la base del estado dañada, la parada abrupta y la caída de un auxiliar. Un disco lleno a mitad de un commit o de una escritura en SQLite puede dejar el clon o el estado inconsistentes.

## Opciones consideradas
Disco:
1. **Reserva**: por debajo de un espacio libre mínimo configurable, el servicio rechaza las escrituras con un error propio y sigue sirviendo lecturas.
2. **Dejar fallar**: la escritura falla cuando lo diga el sistema operativo, con el error `internal`.

Base del estado dañada:
- **a.** Negarse a arrancar con un error explícito y pedir que se restaure una copia.
- **b.** Crear una base vacía y seguir.

## Criterios de evaluación

| Criterio | 1. Reserva | 2. Dejar fallar |
|---|---|---|
| Riesgo de dejar el clon o la base a medias | Bajo | Alto |
| El agente sabe qué ha pasado | Sí (código propio) | No |
| Coste | Comprobar el espacio antes de escribir | Ninguno |

| Criterio | a. No arrancar | b. Base vacía |
|---|---|---|
| Pérdida silenciosa de propuestas, hallazgos y tokens | No | Sí |
| Disponibilidad | Ninguna hasta restaurar | Inmediata |

## Decisión
Se adoptan la **opción 1** y la **a**. El servicio degrada solo lo afectado (un repositorio, un vault, el validador o la búsqueda de un vault) y sigue sirviendo el resto. Con el espacio libre del volumen de datos por debajo de la reserva (por defecto, el mayor de 2 GiB y el 5 % del volumen), rechaza toda escritura con el código nuevo `storage-full` y avisa en la web. Cada operación es atómica frente a una parada abrupta. Si la base del estado no supera la comprobación de integridad al arrancar, el servicio no arranca y explica por qué.

## Consecuencias
- **Positivas:** ningún fallo de recursos deja datos a medias. El estado que no se puede recalcular nunca se pierde en silencio.
- **Negativas / costes asumidos:** una base dañada deja el sistema parado hasta restaurar una copia (objetivo de recuperación de NFR-034).
- **Impacto en otras secciones o issues:** MCP-016 y API-006 (nuevo código `storage-full`), UI-003 (nuevos avisos), §11 (Gitea \#17 (histórico): escrituras con Gitea caído), §14 (Gitea \#22 (histórico): política de reinicio del contenedor).
