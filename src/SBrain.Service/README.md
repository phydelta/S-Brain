# Servicio de S-Brain — primera entrega v0

El host ASP.NET Core aloja el núcleo y mantiene un escritor y un trabajador de sincronización por repositorio, sin transporte MCP ni interfaz web. La API HTTP `1.0` vive en `/api/v1/`; el contrato MCP objetivo se anuncia por separado (`0.1`). Véase [ADR-0118](../../docs/adr/0118-versionado-independiente-de-la-api-http.md).

El servicio lee `repos.yaml` y, si existe, `settings.yaml` en `/config`. Usa `/data` para los clones (`repos/`), `state.db` y los bundles de sincronización; los índices están en `.kb/search.db` en cada vault. En esta entrega `settings.yaml` admite `sync.interval_seconds`, `sync.retry_max_seconds`, `lint.full_interval_hours`, `git.owner_name`, `git.owner_email` y `limits.mcp_response_chars` (40 000 por defecto). Las listas recortan cada página al límite de respuesta y el cursor retoma el primer elemento no devuelto. El auxiliar se configura con `SBrain:MermaidDirectory`; si no está disponible, los bloques no comprobados no avanzan la marca persistente de revalidación.

El lint determinista fija los checkouts durante la evaluación para mantener coherentes las referencias cruzadas. Las escrituras e integraciones que necesiten mover un checkout esperan a que acabe; los transportes remotos no usan ese turno.

El host se enlaza por HTTPS a loopback en el puerto 8443. `GET /api/v1/status` informa solo de disponibilidad y versiones. Las demás rutas y OpenAPI requieren un token Bearer de agente; las claves no forman parte de la configuración. La emisión y revocación desde la web, las credenciales GitHub y el despliegue LAN quedan en [#21](https://github.com/phydelta/S-Brain/issues/21). El estado por repositorio, la sincronización manual, la resolución de conflictos y la reconstrucción de índice son operaciones internas para el propietario, no rutas de agente.

| Implementado y publicado | Pendiente, sin ruta anunciada |
|---|---|
| Estado y documento OpenAPI 3.1 | Adaptador MCP, catálogo restante de contexto/lectura (`list_vaults`, `read_page`, `get_links`, `get_log`) y prompts: [#17](https://github.com/phydelta/S-Brain/issues/17) |
| `get_instructions`, `list_index`, `search` | `list_sources`, `read_source_text`, `get_source_file`, `register_source`, `submit_ingest`, `archive_answer`, subida y descarga: [#18](https://github.com/phydelta/S-Brain/issues/18) |
| `run_lint`, `get_lint_findings` (determinista) | `write_page` de agente (contrato de entrada, autoría e idempotencia HTTP): [#17](https://github.com/phydelta/S-Brain/issues/17). La web del propietario ([#20](https://github.com/phydelta/S-Brain/issues/20)) usa el escritor y el validador en proceso. |
|  | Propuestas y política v1: [#22](https://github.com/phydelta/S-Brain/issues/22) |
