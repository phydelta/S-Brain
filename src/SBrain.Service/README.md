# Servicio de S-Brain — primera entrega v0

El host ASP.NET Core aloja el núcleo y mantiene un escritor y un trabajador de sincronización por repositorio, sin transporte MCP ni interfaz web. La API HTTP `1.0` vive en `/api/v1/`; el contrato MCP objetivo se anuncia por separado (`0.1`). Véase [ADR-0118](../../docs/adr/0118-versionado-independiente-de-la-api-http.md).

El servicio lee `repos.yaml` y, si existe, `settings.yaml` en `/config`. Usa `/data` para los clones (`repos/`), `state.db` y los bundles de sincronización; los índices están en `.kb/search.db` en cada vault. En esta entrega `settings.yaml` admite `sync.interval_seconds`, `sync.retry_max_seconds`, `lint.full_interval_hours`, `git.owner_name`, `git.owner_email`, `storage.reserve_gib`, `storage.reserve_percent` (2 GiB y 5 % por defecto; rige el mayor) y `limits.mcp_response_chars` (40 000 por defecto). Las listas recortan cada página al límite de respuesta y el cursor retoma el primer elemento no devuelto. El auxiliar se configura con `SBrain:MermaidDirectory`; si no está disponible, los bloques no comprobados no avanzan la marca persistente de revalidación.

El lint determinista fija los checkouts durante la evaluación para mantener coherentes las referencias cruzadas. Las escrituras e integraciones que necesiten mover un checkout esperan a que acabe; los transportes remotos no usan ese turno.

El host se enlaza por HTTPS a loopback en el puerto 8443. `GET /api/v1/status` informa solo de disponibilidad y versiones. Las demás rutas y OpenAPI requieren un token Bearer de agente; las claves no forman parte de la configuración. La emisión y revocación desde la web, las credenciales GitHub y el despliegue LAN quedan en [#21](https://github.com/phydelta/S-Brain/issues/21). El estado por repositorio, la sincronización manual, la resolución de conflictos y la reconstrucción de índice son operaciones internas para el propietario, no rutas de agente.

Rutas de agente publicadas (todas bajo `/api/v1/`, con token Bearer salvo `status`):

| Grupo | Rutas |
|---|---|
| Contexto y lectura | `ops/list_vaults`, `ops/get_instructions`, `ops/search`, `ops/read_page`, `ops/list_index`, `ops/get_links`, `ops/get_log` |
| Fuentes | `ops/list_sources`, `ops/read_source_text`, `ops/get_source_file` y `files/{id}` (descarga de un solo uso), `uploads` (subida previa a `register_source` o `add_asset`) |
| Escritura | `ops/register_source`, `ops/write_page`, `ops/submit_ingest`, `ops/archive_answer` |
| Lint | `ops/run_lint`, `ops/get_lint_findings` |
| Prompts MCP | `prompts/ingest`, `prompts/query` |

Las lecturas se anclan al commit servido: la respuesta incluye `version` y los cursores (HMAC efímero) quedan ligados al vault, los filtros y ese commit; un cursor ajeno, manipulado o de antes de un reinicio devuelve `invalid-arguments`. Si el índice no está disponible, `search` devuelve `index-unavailable` sin resultados parciales. Las propuestas y la política v1 siguen pendientes en [#22](https://github.com/phydelta/S-Brain/issues/22); la web del propietario ([#20](https://github.com/phydelta/S-Brain/issues/20)) usa el escritor y el validador en proceso.

## Demostración Docker local

La comprobación local usa un certificado autofirmado temporal, un vault sin datos reales y una contraseña de demostración incluida solo en `deploy/docker-demo/owner-password.txt`.

```powershell
docker compose up --build -d
```

Abrir `https://localhost:8443/login`. Iniciar sesión con la contraseña temporal `SBrain-Demo-2026!`. La persistencia queda en el volumen `sbrain-data`; detenerla con `docker compose down` y conservar los datos.

## Escrituras e idempotencia

Toda escritura devuelve en cuanto el commit está confirmado en el clon local, sin esperar al remoto: `outcome` (`committed` o `conflict`), `commit`, `version` y `published`, que se recalcula en cada respuesta según el estado de publicación.

`request_id` es opcional (1..64 caracteres imprimibles). La clave es el SHA-256 de herramienta, token y `request_id`; el recibo se guarda en `state.db` en el mismo turno del escritor que confirma el commit y se conserva 24 horas, también tras reiniciar:

- Un reintento con la misma clave devuelve el resultado registrado (mismo commit o mismo conflicto) sin volver a validar, confirmar, abrir conflicto ni añadir al log.
- Las llamadas concurrentes con la misma clave esperan al primer resultado; nunca generan dos commits.
- Commit y recibo no forman una transacción atómica entre Git y SQLite. Antes de mover la rama, el escritor registra en ``state.db`` la transición planificada junto con su recibo. Si el proceso se interrumpe entre mover la rama y cerrar la transición, al reabrir el repositorio se completa la transición con su recibo, y el reintento devuelve ese commit sin crear un segundo commit.
- `validation-failed` no se guarda y no escribe nada: el reintento con el mismo `request_id` se evalúa de nuevo, de modo que el agente puede corregir el contenido y reutilizarlo.
