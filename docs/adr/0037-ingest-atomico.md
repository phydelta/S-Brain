# ADR-0037 — Un ingest se confirma entero en un solo commit, o como una sola propuesta

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#11 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ING-026 a ING-032 |

## Contexto
Un ingest toca varias páginas (la página `source`, entidades, conceptos, síntesis, diagramas), además de `index.md` y `log.md` (borrador §7). La issue Gitea \#11 (histórico) pregunta si se confirma en un único commit y qué pasa si falla a mitad.

En el borrador, el agente escribía cada página con `write_page` y cada escritura hacía commit y push (§10). Un ingest a medias deja la wiki en un estado que nadie ha decidido: páginas nuevas sin su entrada en el log, o la página `source` sin las páginas que la desarrollan. Además, la política de §9 puede exigir propuesta para unas páginas y no para otras.

## Opciones consideradas
1. **Conjunto atómico**: el agente envía todos los cambios del ingest en una sola petición. El sistema valida el conjunto entero y lo confirma en un solo commit, o no confirma nada. Si §9 exige propuesta para alguna parte, todo el conjunto va como una sola propuesta.
2. **Commit por escritura**: cada página se escribe y se confirma por separado; al final, un commit con `index.md` y `log.md`. Si falla a mitad, los cambios parciales aparecen como estado computado.

## Criterios de evaluación

| Criterio | 1. Conjunto atómico | 2. Commit por escritura |
|---|---|---|
| Estado tras un fallo a mitad | Sin cambios | Parcial, visible solo como estado computado |
| Revisión en git | Un commit por fuente | Varios commits por fuente |
| Errores de validación | Todos a la vez, de todas las páginas | Uno por escritura, sobre la marcha |
| Mezcla de escritura directa y propuesta | Nunca: el conjunto va entero por una vía | Posible, con el ingest repartido |
| Complejidad para el agente | Prepara todo antes de enviar | Escribe a medida que avanza |

## Decisión
- Un ingest es un **conjunto de cambios** que el agente envía en una sola petición, con la fuente, la versión base y la lista de cambios.
- El sistema valida el conjunto entero antes de confirmar nada. Si algo falla, lo rechaza entero y devuelve todos los errores.
- Si se puede escribir directamente, el sistema lo confirma en **un solo commit** (con la entrada de `log.md`) y lo publica.
- Si la política de §9 exige propuesta para cualquier cambio del conjunto, el conjunto entero se guarda como **una sola propuesta**. Al aprobarla, se confirma en un solo commit.
- El conjunto solo afecta al vault de la fuente. No puede borrar ni renombrar páginas, ni registrar fuentes: esas son otras operaciones.

## Consecuencias
- **Positivas:** nunca queda un ingest a medias. Cada commit de ingest se puede revisar o revertir como una unidad. El agente corrige todos los errores en un solo intento (FM-005).
- **Negativas / costes asumidos:**
  - El agente tiene que preparar todo el ingest antes de enviarlo. Si la fuente es muy grande, el conjunto también.
  - Una sola página que requiera propuesta convierte en propuesta todo el ingest.
- **Impacto en otras secciones o issues:** §8.2 (Gitea \#15 (histórico): forma de la petición de ingest), §9 (Gitea \#16 (histórico): propuestas con varios ficheros; si el propietario puede editar la propuesta antes de aprobarla), §11 (Gitea \#17 (histórico): versión base y cambios concurrentes).
