# Servicio de S-Brain

El host ASP.NET Core aloja el núcleo, la API HTTP y la web del propietario, y mantiene un escritor y un trabajador de sincronización por repositorio. La API HTTP `1.0` vive en `/api/v1/`; el contrato MCP, también `1.0`, se versiona por separado y lo implementa el adaptador [`sbrain-mcp`](../SBrain.Mcp/README.md). Véase [ADR-0118](../../docs/adr/0118-versionado-independiente-de-la-api-http.md).

El servicio lee `repos.yaml` y, si existe, `settings.yaml` en `/config`. Usa `/data` para los clones (`repos/`), `state.db` y los bundles; los índices están en `.kb/search.db` en cada vault. El validador de Mermaid se configura con `SBrain:MermaidDirectory`; si no está disponible, los bloques no comprobados no avanzan la marca persistente de revalidación.

El lint determinista fija los checkouts durante la evaluación para mantener coherentes las referencias cruzadas. Las escrituras e integraciones que necesiten mover un checkout esperan a que acabe; los transportes remotos no usan ese turno.

La instalación, la configuración y la demostración con Docker están en el [manual de operación](../../docs/operacion.md).

## Web y API

El servicio escucha por HTTPS en el puerto 8443; HTTP plano exige `server.allow_http`. Fuera de un contenedor solo atiende en *loopback*.

- La **web** exige la sesión del propietario. En ella se leen y editan las páginas y las fuentes, se deciden las propuestas, se resuelven los conflictos y se revisan los hallazgos.
- La **API** exige un token Bearer de agente, salvo `GET /api/v1/status`, que informa solo de disponibilidad y versiones. Las operaciones propias del propietario no son rutas de agente.

Rutas de agente (todas bajo `/api/v1/`):

| Grupo | Rutas |
|---|---|
| Contexto y lectura | `ops/list_vaults`, `ops/get_instructions`, `ops/search`, `ops/read_page`, `ops/list_index`, `ops/get_links`, `ops/get_log` |
| Fuentes | `ops/list_sources`, `ops/read_source_text`, `ops/get_source_file` y `files/{id}` (descarga de un solo uso), `uploads` (subida previa a `register_source` o `add_asset`) |
| Escritura | `ops/register_source`, `ops/write_page`, `ops/submit_ingest`, `ops/archive_answer`, `ops/rename_page`, `ops/delete_page`, `ops/retire_source` |
| Propuestas | `ops/list_proposals`, `ops/get_proposal`, `ops/propose_rules_change` |
| Lint | `ops/run_lint`, `ops/get_lint_findings`, `ops/get_semantic_lint_scope`, `ops/report_lint_findings`, `ops/close_semantic_lint`, `ops/resolve_lint_finding` |
| Prompts MCP | `prompts/ingest`, `prompts/query`, `prompts/lint` |

Las lecturas se anclan al commit servido: la respuesta incluye `version` y los cursores (HMAC efímero) quedan ligados al vault, los filtros y ese commit; un cursor ajeno, manipulado o de antes de un reinicio devuelve `invalid-arguments`. Las listas recortan cada página a `limits.mcp_response_chars` (40 000 por defecto) y el cursor retoma el primer elemento no devuelto. Si el índice no está disponible, `search` devuelve `index-unavailable` sin resultados parciales.

## Escrituras e idempotencia

Toda escritura responde sin esperar al remoto, en cuanto el commit está confirmado en el clon local o la propuesta está guardada: `outcome` (`committed`, `proposed` o `conflict`), `commit`, `version` y `published`, que se recalcula en cada respuesta según el estado de publicación.

`request_id` es opcional (1..64 caracteres imprimibles). La clave es el SHA-256 de herramienta, token y `request_id`; el recibo se guarda en `state.db` en el mismo turno del escritor que confirma el commit y se conserva 24 horas, también tras reiniciar:

- Un reintento con la misma clave devuelve el resultado registrado (mismo commit o mismo conflicto) sin volver a validar, confirmar, abrir conflicto ni añadir al log.
- Las llamadas concurrentes con la misma clave esperan al primer resultado; nunca generan dos commits.
- Commit y recibo no forman una transacción atómica entre Git y SQLite. Antes de mover la rama, el escritor registra en ``state.db`` la transición planificada junto con su recibo. Si el proceso se interrumpe entre mover la rama y cerrar la transición, al reabrir el repositorio se completa la transición con su recibo, y el reintento devuelve ese commit sin crear un segundo commit.
- `validation-failed` no se guarda y no escribe nada: el reintento con el mismo `request_id` se evalúa de nuevo, de modo que el agente puede corregir el contenido y reutilizarlo.
