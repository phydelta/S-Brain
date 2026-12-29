# Adaptador MCP local `sbrain-mcp`

Proceso local que el cliente de IA lanza por stdio. Implementa el contrato MCP `1.0` con el SDK oficial de C# (`ModelContextProtocol.Core`) y traduce cada herramienta y cada prompt a la API HTTP `/api/v1/` del servicio. No clona ni lee el repositorio, y no valida, escribe, indexa ni ejecuta lint por su cuenta. Tampoco guarda en caché resultados ni recibos de idempotencia: el `request_id` viaja al servicio, que es quien lo resuelve.

## Catálogo

- Herramientas (26):
  - Lectura (`readOnlyHint`): `list_vaults`, `get_instructions`, `search`, `read_page`, `list_index`, `get_links`, `get_log`, `list_sources`, `read_source_text`, `get_source_file`, `get_lint_findings`, `get_semantic_lint_scope`, `list_proposals`, `get_proposal`.
  - Escritura (admiten `request_id` opcional de 1 a 64 caracteres): `register_source`, `write_page`, `submit_ingest`, `archive_answer`, `rename_page`, `propose_rules_change`.
  - Destructivas (`destructiveHint`, también con `request_id`): `delete_page` y `retire_source`. La primera llamada devuelve el impacto y un `confirmation_token`; solo la segunda, con ese token, hace el cambio.
  - Lint: `run_lint`, `report_lint_findings`, `close_semantic_lint`, `resolve_lint_finding`.
  - Ninguna es de mundo abierto. Todas devuelven contenido estructurado y su texto JSON equivalente.
  - Según la política del vault, una escritura se confirma o queda como propuesta para que la decida el propietario.
- Prompts (3): `ingest` (`vault` y `source` opcional), `query` (`question` y `vault` opcional) y `lint` (`vault` y `scope` opcional).
- Instrucciones de sesión: indican la versión del contrato y remiten a `get_instructions`.
- Errores: se devuelven como resultado con `isError` y `{"error": {"code", "message", "details"?}}` con los códigos del catálogo del servicio. El adaptador añade `service-unavailable` (no hay conexión con el servicio), `unauthorized`, `local-file-error` y `too-large`.

## Configuración

Ruta por defecto de `mcp.yaml`, que puede cambiarse con `--config <ruta>`:

- Windows: `%APPDATA%\S-Brain\mcp.yaml`
- macOS: `~/Library/Application Support/S-Brain/mcp.yaml`
- Linux: `$XDG_CONFIG_HOME/s-brain/mcp.yaml` (o `~/.config/s-brain/mcp.yaml`)

```yaml
service_url: "https://sbrain.local:8443"
token_file: "token"            # relativo a la carpeta de mcp.yaml; SBRAIN_TOKEN tiene prioridad
ca_file: "ca.pem"              # opcional, para una CA privada
allow_http: false              # http:// solo se admite con true explícito
allowed_read_dirs: ["/home/usuario/Documentos/fuentes"]
allowed_write_dirs: ["/home/usuario/Descargas/s-brain"]
log:
  level: info                  # error | warning | info | debug; se escribe en stderr
```

Ficheros locales:

- `register_source` y `add_asset` (dentro de `submit_ingest`) admiten `file_path`. El adaptador sube el fichero a `/uploads` y envía el identificador resultante.
- `get_source_file` admite `save_to` para guardar el fichero en disco.
- Las rutas deben ser absolutas. Si se indican `allowed_read_dirs` o `allowed_write_dirs`, deben estar además dentro de una de esas carpetas; sin ellas se admite cualquier ruta no oculta, así que conviene configurarlas.
- Se rechazan con `local-file-error`:
  - los componentes ocultos;
  - el propio fichero del token;
  - un `save_to` que ya existe;
  - lo que no sea un fichero regular.
- El destino se crea en exclusiva (nunca sobrescribe) y se borra si la transferencia falla, de modo que no queda una copia parcial.
- Sin `save_to`, los ficheros mayores que el límite en línea del servicio (5 MiB por defecto) devuelven `too-large`.

## Uso

```console
sbrain-mcp check [--config <ruta>]   # configuración, conexión, certificado, versión y token
sbrain-mcp [--config <ruta>]         # atiende por stdio
dotnet publish src/SBrain.Mcp -c Release -r <rid>   # ejecutable autocontenido de un solo fichero
```

No hace falta compilarlo: la imagen del servicio incluye el de cada plataforma y la web lo ofrece en **Tokens de API**, con los pasos de instalación.

`check` muestra `[OK]`, `[AVISO]` o `[FALLO]` en cada comprobación y termina con código 0 solo si todas pasan. Al arrancar sin servicio, el adaptador sigue atendiendo y cada llamada devuelve `service-unavailable` hasta que el servicio vuelve.
