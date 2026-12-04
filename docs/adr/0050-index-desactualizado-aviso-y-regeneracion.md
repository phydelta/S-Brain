# ADR-0050 — Un `index.md` desactualizado se avisa y se regenera en la siguiente escritura

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#14 (histórico) |
| Sustituye a | — |
| Requisitos derivados | IDX-003, IDX-009, IDX-010 |

## Contexto
Con ADR-0049, el sistema regenera `index.md` en cada commit que hace en un vault. Pero el contenido también cambia por edición externa (ALC-012): una página creada en Obsidian y subida con git deja el índice desactualizado hasta que alguien lo regenere. Los procesos automáticos de v1 son el lint determinista, la sincronización y el reindexado (ADR-0010), y el lint no corrige (ADR-0048). VAULT-020 ya establece que el sistema no repara por su cuenta los cambios externos.

## Opciones consideradas
1. **Aviso y regeneración en la siguiente escritura**: el lint determinista señala el índice desactualizado; el sistema lo regenera en su próximo commit en ese vault, y el propietario puede forzarlo desde la web.
2. **Commit automático**: al incorporar cambios del remoto, el sistema regenera `index.md` y lo confirma en un commit propio.

## Criterios de evaluación

| Criterio | 1. Aviso y siguiente escritura | 2. Commit automático |
|---|---|---|
| Coherencia con ADR-0010, ADR-0048 y VAULT-020 | Total | Añade un proceso automático que escribe |
| Tiempo con el índice desactualizado | Hasta la siguiente escritura o la regeneración manual | Ninguno tras la sincronización |
| Commits que nadie ha pedido | Ninguno | Uno tras cada cambio externo |
| Riesgo de bucles o carreras con la edición externa | Ninguno | Commits que compiten con los del editor externo |

## Decisión
Cuando `index.md` no coincide con lo que generaría el sistema, el lint determinista lo señala con la regla `index-stale` (aviso). El sistema **no** hace un commit solo para corregirlo: lo regenera en el siguiente commit que haga en ese vault, por cualquier motivo. El propietario puede pedir la regeneración desde la web, como una operación con su propio commit.

## Consecuencias
- **Positivas:** ningún proceso automático nuevo escribe en los repositorios. La edición externa no provoca commits del sistema.
- **Negativas / costes asumidos:** un vault que solo se edita por fuera puede tener el índice desactualizado durante un tiempo. Quien lo use sin el sistema lo ve desactualizado hasta que alguien lo regenere.
- **Impacto en otras secciones o issues:** §7.3.1 (nueva regla `index-stale`), §8.3 (Gitea \#20 (histórico): acción de regenerar), §11 (Gitea \#17 (histórico): el commit de regeneración y sus *trailers*).
