# ADR-0053 — `log.md` registra las operaciones de conocimiento y de estructura

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#14 (histórico) |
| Sustituye a | — |
| Requisitos derivados | IDX-015 a IDX-029 |

## Contexto
El borrador (§5, §7) describe `log.md` como un registro cronológico *append-only* con un prefijo parseable. ADR-0038 y ADR-0043 ya decidieron que las entradas de ingest y de archivado las genera el sistema, en el mismo commit. La issue Gitea \#14 (histórico) pregunta qué otras operaciones dejan entrada y si el log es redundante con `git log`, que ya registra todos los cambios con *trailers* que identifican la operación (ING-035, QRY-024). Los nombres que aparecen en el log son texto y no se reescriben al renombrar (ING-034).

## Opciones consideradas
1. **Operaciones de conocimiento y de estructura**: ingest, archivado de una respuesta, registro y retirada de fuentes, renombrado y borrado de páginas.
2. **Solo ingest y query**: el log es el diario de lo que aporta el LLM; todo lo demás queda solo en git.
3. **Todas las escrituras**: también las ediciones de páginas desde la web o por MCP.

## Criterios de evaluación

| Criterio | 1. Conocimiento y estructura | 2. Solo ingest y query | 3. Todas |
|---|---|---|---|
| Duplicación con `git log` | Baja | Mínima | Casi total |
| Seguir un slug antiguo de una entrada | Sí, por las entradas `rename` | No | Sí |
| Saber qué fuentes se registraron o retiraron sin git | Sí | No | Sí |
| Tamaño del log | Moderado | Pequeño | Grande |

## Decisión
`log.md` lo escribe **solo el sistema**, añadiendo entradas al final y sin modificar las anteriores. Dejan entrada estas operaciones, en el mismo commit que las confirma: `ingest`, `query` (archivado), `register` (registrar una fuente), `retire` (retirar una fuente o una imagen), `rename` (renombrar o mover una página) y `delete` (borrar una página). Las ediciones normales de páginas, los cambios de `vault.yaml` o de `schema/`, la regeneración del índice y el lint no dejan entrada.

**Por qué no es redundante con `git log`:** `log.md` es un resumen legible de cómo evoluciona el conocimiento del vault, que viaja con el contenido y se lee sin herramientas de git (ALC-012), en el idioma del vault y con nombres de página en lugar de rutas y hashes. `git log` es el registro completo y la fuente de la autoría (ADR-0020). Para que no diverjan: cada entrada se escribe en el mismo commit que la operación que describe, nunca se reconstruye a partir del historial y nunca se edita después.

## Consecuencias
- **Positivas:** el log responde a qué se ha incorporado, qué fuentes hay y cómo se llaman ahora las páginas, sin consultar git. Las entradas `rename` permiten seguir los slugs de entradas antiguas.
- **Negativas / costes asumidos:** las ediciones normales solo se ven en git. Una edición externa del log no se repara (la señala el lint).
- **Impacto en otras secciones o issues:** §6.2 (VAULT-018, VAULT-019), §6.5 (BIN-014) y §7.1 (ING-036) generan entrada; §11 (Gitea \#17 (histórico): *trailers* de las operaciones nuevas); §8.2 (Gitea \#15 (histórico)) y §8.3 (Gitea \#20 (histórico): lectura y cronología).
