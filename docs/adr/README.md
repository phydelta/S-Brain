# Registro de decisiones (ADR)

Cada decisión de arquitectura o de alcance con alternativas reales queda registrada aquí como un ADR (*Architecture Decision Record*). El proceso está en [ADR-0001](0001-registrar-decisiones-con-adr.md).

> **Trazabilidad de la migración a GitHub:** ADR-0116 sustituye las decisiones vigentes sobre proveedor que antes nombraban Gitea. Las referencias a Gitea que permanecen en ADR anteriores son históricas: describen el contexto en que se aceptaron. En la especificación vigente se aplica ADR-0116.

## Proceso

1. Se copia [`0000-plantilla.md`](0000-plantilla.md) como `NNNN-titulo-en-kebab-case.md`, con el siguiente número libre.
2. Se rellena y se propone en una PR, con estado `Propuesta`.
3. Al fusionar la PR, el estado pasa a `Aceptada` (o `Rechazada`, que también se conserva).
4. Una decisión aceptada **no se edita** salvo para corregir la redacción. Para cambiarla se crea un ADR nuevo con `Sustituye a: ADR-NNNN`, y el antiguo pasa a `Sustituida por ADR-MMMM`.

Estados posibles: `Propuesta` · `Aceptada` · `Rechazada` · `Obsoleta` · `Sustituida por ADR-NNNN`.

## Índice

| ADR | Título | Estado | Fecha | Issue |
|---|---|---|---|---|
| [0001](0001-registrar-decisiones-con-adr.md) | Registrar las decisiones con ADR | Aceptada | 2026-11-08 | Gitea \#1 (histórico) |
| [0002](0002-web-lectura-escritura.md) | La web es de lectura y escritura | Aceptada | 2026-11-08 | Gitea \#1 (histórico), Gitea \#20 (histórico) |
| [0003](0003-agentes-v1-claude-code-local.md) | Agentes en v1: Claude Code local vía MCP | Aceptada | 2026-11-08 | Gitea \#1 (histórico), Gitea \#15 (histórico) |
| [0004](0004-acceso-solo-lan-vpn.md) | Acceso solo por red local / VPN | Aceptada | 2026-11-08 | Gitea \#1 (histórico), Gitea \#18 (histórico) |
| [0005](0005-llm-solo-desde-claude-code.md) | Operaciones con LLM solo desde Claude Code vía MCP | Aceptada | 2026-11-08 | Gitea \#1 (histórico), Gitea \#20 (histórico) |
| [0006](0006-sistema-mono-usuario.md) | Sistema mono-usuario y no-objetivos permanentes | Aceptada | 2026-11-08 | Gitea \#2 (histórico) |
| [0007](0007-repos-contenido-solo-gitea-v1.md) | Repositorios de contenido solo en Gitea en v1 | Sustituida por ADR-0116 | 2026-11-08 | Gitea \#2 (histórico) |
| [0008](0008-idioma-del-contenido.md) | Idioma del contenido: por vault, con excepción por página | Aceptada | 2026-11-08 | Gitea \#2 (histórico) |
| [0009](0009-propuestas-de-cambio-en-v1.md) | Propuestas de cambio con revisión humana en v1 | Aceptada | 2026-11-08 | Gitea \#2 (histórico) |
| [0010](0010-procesos-automaticos-v1.md) | Procesos automáticos en v1 | Sustituida por ADR-0116 | 2026-11-08 | Gitea \#2 (histórico) |
| [0011](0011-conflictos-resueltos-por-humano.md) | Los conflictos de escritura los resuelve el propietario desde la web | Aceptada | 2026-11-08 | Gitea \#2 (histórico) |
| [0012](0012-gestion-de-repos-y-vaults.md) | Gestión de repositorios y vaults en v1 | Aceptada | 2026-11-08 | Gitea \#2 (histórico) |
| [0013](0013-stack-tecnologico-dotnet.md) | Stack tecnológico: .NET, con auxiliares solo donde no haya alternativa | Aceptada | 2026-11-08 | Gitea \#3 (histórico) |
| [0014](0014-vaults-descubiertos-por-marcador.md) | Los vaults se descubren por un marcador en su carpeta | Aceptada | 2026-11-09 | Gitea \#4 (histórico) |
| [0015](0015-configuracion-de-repos-por-instalacion.md) | La configuración de repositorios es un fichero único de la instalación | Aceptada | 2026-11-09 | Gitea \#4 (histórico) |
| [0016](0016-sin-vistas-por-consumidor-en-v1.md) | Sin vistas de repositorios por consumidor en v1 | Aceptada | 2026-11-09 | Gitea \#4 (histórico) |
| [0017](0017-carpetas-por-dominio-tipo-en-frontmatter.md) | Carpetas libres por dominio; el tipo de página va en el frontmatter | Aceptada | 2026-11-09 | Gitea \#5 (histórico) |
| [0018](0018-nombre-de-pagina-unico-en-el-vault.md) | El nombre de una página es único en su vault | Aceptada | 2026-11-09 | Gitea \#5 (histórico) |
| [0019](0019-renombrar-y-borrar-paginas.md) | Renombrar reescribe los enlaces; borrar avisa y pide confirmación | Aceptada | 2026-11-09 | Gitea \#5 (histórico) |
| [0020](0020-metadatos-de-historial-calculados-de-git.md) | Fechas y estado de revisión de una página se calculan de git | Aceptada | 2026-11-09 | Gitea \#6 (histórico) |
| [0021](0021-fuente-obligatoria-para-agentes.md) | Toda página escrita por un agente cita al menos una fuente o una página | Aceptada | 2026-11-09 | Gitea \#6 (histórico) |
| [0022](0022-esquema-de-frontmatter-cerrado.md) | Esquema de frontmatter cerrado, con un mapa `extra` libre | Aceptada | 2026-11-09 | Gitea \#6 (histórico) |
| [0023](0023-wikilinks-compatibles-con-obsidian.md) | Wikilinks compatibles con Obsidian, resueltos por slug; embeds solo de imágenes | Aceptada | 2026-11-09 | Gitea \#7 (histórico) |
| [0024](0024-cite-key-es-el-nombre-de-la-fuente.md) | La cite-key de una fuente es su nombre | Aceptada | 2026-11-09 | Gitea \#7 (histórico) |
| [0025](0025-enlaces-entre-vaults-en-v1.md) | Enlaces y citas entre vaults desde v1 | Aceptada | 2026-11-09 | Gitea \#7 (histórico) |
| [0026](0026-binarios-de-raw-en-git-lfs.md) | Los ficheros de `raw/` van a Git LFS, salvo una lista cerrada de formatos de texto | Aceptada | 2026-11-09 | Gitea \#8 (histórico) |
| [0027](0027-retirar-fuentes-sin-sustitucion.md) | Una fuente se puede retirar con aviso, pero no sustituir | Aceptada | 2026-11-09 | Gitea \#8 (histórico) |
| [0028](0028-mermaid-unico-motor-de-diagramas-v1.md) | Mermaid es el único motor de diagramas en v1, validado con su parser oficial | Aceptada | 2026-11-09 | Gitea \#9 (histórico) |
| [0029](0029-excalidraw-fuera-de-v1.md) | Excalidraw queda fuera de v1 | Aceptada | 2026-11-09 | Gitea \#9 (histórico) |
| [0030](0030-tipo-de-diagrama-calculado.md) | El tipo de diagrama se calcula; sin `diagram_type` en el frontmatter | Aceptada | 2026-11-09 | Gitea \#9 (histórico) |
| [0031](0031-vista-previa-de-mermaid-en-el-editor.md) | Vista previa en vivo de los diagramas Mermaid al editar en la web | Aceptada | 2026-11-09 | Gitea \#9 (histórico), Gitea \#20 (histórico) |
| [0032](0032-reglas-de-maquina-en-vault-yaml.md) | Las reglas que aplica el sistema van en `vault.yaml`; `AGENTS.md` es solo prosa | Aceptada | 2026-11-09 | Gitea \#10 (histórico) |
| [0033](0033-reglas-comunes-generadas-por-el-sistema.md) | Las reglas comunes las genera el sistema; `AGENTS.md` solo contiene lo propio del vault | Aceptada | 2026-11-09 | Gitea \#10 (histórico) |
| [0034](0034-agentes-solo-proponen-cambios-a-las-reglas.md) | Un agente solo puede proponer cambios a las reglas de un vault | Aceptada | 2026-11-09 | Gitea \#10 (histórico) |
| [0035](0035-fuente-pendiente-sin-pagina-source.md) | Una fuente está pendiente de ingerir mientras no tenga página `source` | Aceptada | 2026-11-09 | Gitea \#11 (histórico) |
| [0036](0036-ingest-supervisado-en-la-sesion.md) | El ingest se supervisa en la sesión de Claude Code; sin lote en v1 | Aceptada | 2026-11-09 | Gitea \#11 (histórico) |
| [0037](0037-ingest-atomico.md) | Un ingest se confirma entero en un solo commit, o como una sola propuesta | Aceptada | 2026-11-09 | Gitea \#11 (histórico) |
| [0038](0038-log-y-commit-del-ingest-generados.md) | La entrada de `log.md` y el mensaje de commit de un ingest los genera el sistema | Aceptada | 2026-11-09 | Gitea \#11 (histórico) |
| [0039](0039-texto-extraido-como-dato-derivado.md) | El sistema extrae el texto de las fuentes como dato derivado, no versionado | Aceptada | 2026-11-09 | Gitea \#11 (histórico) |
| [0040](0040-sin-descarga-de-urls-en-v1.md) | El sistema no descarga URLs en v1; las fuentes web las obtiene el agente | Aceptada | 2026-11-09 | Gitea \#11 (histórico) |
| [0041](0041-archivar-a-peticion-del-propietario.md) | Una respuesta se archiva solo a petición del propietario, según la política de §9 | Aceptada | 2026-11-09 | Gitea \#12 (histórico) |
| [0042](0042-archivar-respuesta-operacion-propia.md) | Archivar una respuesta es una operación propia y atómica | Aceptada | 2026-11-09 | Gitea \#12 (histórico) |
| [0043](0043-log-solo-de-respuestas-archivadas.md) | Solo las respuestas archivadas dejan entrada en `log.md` | Aceptada | 2026-11-09 | Gitea \#12 (histórico) |
| [0044](0044-hallazgos-semanticos-en-almacen-del-sistema.md) | Los hallazgos semánticos los registra Claude Code y los guarda el sistema, fuera de git | Aceptada | 2026-11-09 | Gitea \#13 (histórico) |
| [0045](0045-excepciones-de-lint-en-vault-yaml.md) | Las excepciones al lint determinista se declaran en `vault.yaml` | Aceptada | 2026-11-09 | Gitea \#13 (histórico) |
| [0046](0046-verificacion-de-citas-en-v1.md) | La verificación de citas entra en v1 como regla semántica acotada | Aceptada | 2026-11-09 | Gitea \#13 (histórico) |
| [0047](0047-lint-semantico-incremental.md) | El lint semántico revisa por defecto lo cambiado desde el último lint y sus vecinas | Aceptada | 2026-11-09 | Gitea \#13 (histórico) |
| [0048](0048-lint-determinista-sin-bloqueo-ni-correccion.md) | El lint determinista se recalcula solo, no bloquea escrituras y no corrige | Aceptada | 2026-11-09 | Gitea \#13 (histórico) |
| [0049](0049-index-generado-por-el-sistema.md) | `index.md` lo genera el sistema y se versiona | Aceptada | 2026-11-10 | Gitea \#14 (histórico) |
| [0050](0050-index-desactualizado-aviso-y-regeneracion.md) | Un `index.md` desactualizado se avisa y se regenera en la siguiente escritura | Aceptada | 2026-11-10 | Gitea \#14 (histórico) |
| [0051](0051-resumen-de-pagina-en-el-frontmatter.md) | El resumen de una página va en la clave `summary` del frontmatter | Aceptada | 2026-11-10 | Gitea \#14 (histórico) |
| [0052](0052-sin-indices-por-carpeta.md) | Sin índices por carpeta: la navegación jerárquica la dan el MCP y la web | Aceptada | 2026-11-10 | Gitea \#14 (histórico) |
| [0053](0053-operaciones-que-dejan-entrada-en-log.md) | `log.md` registra las operaciones de conocimiento y de estructura | Aceptada | 2026-11-10 | Gitea \#14 (histórico) |
| [0054](0054-sin-rotacion-del-log-en-v1.md) | Sin rotación de `log.md` en v1 | Aceptada | 2026-11-10 | Gitea \#14 (histórico) |
| [0055](0055-servidor-mcp-local-sin-contenido-propio.md) | El servidor MCP corre en la máquina del propietario, por stdio, y no guarda contenido | Aceptada | 2026-11-10 | Gitea \#15 (histórico) |
| [0056](0056-vault-como-parametro-explicito.md) | El vault es un parámetro explícito de cada herramienta MCP, sin estado de sesión | Aceptada | 2026-11-10 | Gitea \#15 (histórico) |
| [0057](0057-escritura-unica-decide-la-politica.md) | Una sola herramienta por operación de escritura; la política decide si se confirma o se propone | Aceptada | 2026-11-10 | Gitea \#15 (histórico) |
| [0058](0058-herramientas-y-prompts-sin-resources.md) | El servidor MCP ofrece herramientas y prompts, sin resources en v1 | Aceptada | 2026-11-10 | Gitea \#15 (histórico) |
| [0059](0059-confirmacion-en-dos-pasos-por-mcp.md) | Borrar y retirar por MCP se confirman en dos pasos con un token | Aceptada | 2026-11-10 | Gitea \#15 (histórico) |
| [0060](0060-versionado-del-contrato-mcp.md) | Versionado del contrato MCP con cambios compatibles dentro de una versión mayor | Aceptada | 2026-11-10 | Gitea \#15 (histórico) |
| [0061](0061-funciones-del-propietario-fuera-del-mcp.md) | Las funciones reservadas al propietario no se ofrecen por MCP | Aceptada | 2026-11-10 | Gitea \#15 (histórico) |
| [0062](0062-politica-de-escritura-en-vault-yaml.md) | Política de escritura de los agentes en `vault.yaml`: directo salvo borrar y retirar | Aceptada | 2026-11-10 | Gitea \#16 (histórico) |
| [0063](0063-sin-permisos-por-cliente-en-v1.md) | En v1 no hay permisos por cliente: el actor se determina por el canal | Aceptada | 2026-11-10 | Gitea \#16 (histórico) |
| [0064](0064-propuestas-en-almacen-del-sistema.md) | Las propuestas pendientes se guardan en un almacén del sistema, fuera de git | Aceptada | 2026-11-10 | Gitea \#16 (histórico) |
| [0065](0065-propuestas-sin-edicion-al-revisar.md) | Una propuesta se aprueba o se rechaza tal cual, sin editarla | Aceptada | 2026-11-10 | Gitea \#16 (histórico) |
| [0066](0066-propuestas-desfasadas-como-conflicto.md) | Una propuesta desfasada se trata como conflicto, y las propuestas no caducan | Aceptada | 2026-11-10 | Gitea \#16 (histórico) |
| [0067](0067-servicio-central-unico.md) | Arquitectura de servicio central único con un clon por repositorio | Aceptada | 2026-11-10 | Gitea \#24 (histórico) |
| [0068](0068-servicio-en-un-solo-proceso.md) | El servicio se despliega como un solo proceso con la web, la API y los procesos automáticos | Aceptada | 2026-11-10 | Gitea \#24 (histórico) |
| [0069](0069-api-http-json-con-openapi.md) | API HTTP/JSON con OpenAPI, con una operación por herramienta MCP | Sustituida parcialmente por ADR-0118 | 2026-11-10 | Gitea \#24 (histórico) |
| [0070](0070-estado-del-servicio-en-sqlite.md) | El estado del servicio va en SQLite, y los derivados de cada vault en su `.kb/` | Aceptada | 2026-11-10 | Gitea \#24 (histórico) |
| [0071](0071-autenticacion-web-con-contrasena.md) | El propietario entra en la web con una contraseña única y una sesión por cookie | Aceptada | 2026-11-10 | Gitea \#18 (histórico) |
| [0072](0072-tokens-de-api-para-el-agente.md) | El agente se autentica en la API con tokens de API que el propietario emite desde la web | Aceptada | 2026-11-10 | Gitea \#18 (histórico) |
| [0073](0073-https-por-defecto-en-la-lan.md) | La web y la API van por HTTPS por defecto; HTTP plano solo con autorización expresa | Aceptada | 2026-11-10 | Gitea \#18 (histórico) |
| [0074](0074-credenciales-git-de-una-cuenta-de-servicio.md) | Las credenciales git están solo en el servicio y son de una cuenta de servicio de Gitea | Sustituida por ADR-0116 | 2026-11-10 | Gitea \#18 (histórico) |
| [0075](0075-secretos-en-ficheros-montados.md) | Los secretos se leen de ficheros montados, fuera de la configuración, del entorno y del volumen de datos | Aceptada | 2026-11-10 | Gitea \#18 (histórico) |
| [0076](0076-contenido-de-los-vaults-no-confiable.md) | El contenido de los vaults es no confiable: mitigaciones de *prompt injection* | Aceptada | 2026-11-10 | Gitea \#18 (histórico) |
| [0077](0077-sin-cifrado-del-contenido.md) | El sistema no cifra el contenido; la confidencialidad en reposo es del almacenamiento | Aceptada | 2026-11-10 | Gitea \#18 (histórico) |
| [0078](0078-sin-clasificacion-de-vaults-en-v1.md) | Sin clasificación de confidencialidad entre vaults en v1 | Aceptada | 2026-11-10 | Gitea \#18 (histórico) |
| [0079](0079-busqueda-lexica-en-v1-hibrida-despues.md) | Búsqueda léxica en v1; la búsqueda híbrida es una Fase 2 que se planifica al cruzar un umbral | Aceptada | 2026-11-10 | Gitea \#19 (histórico) |
| [0080](0080-embeddings-locales-en-el-servicio.md) | Los embeddings de la Fase 2 se calculan con un modelo local dentro del servicio | Aceptada | 2026-11-10 | Gitea \#19 (histórico) |
| [0081](0081-indexar-paginas-de-la-wiki.md) | Se indexan las páginas de `wiki/`, una por documento en v1 y por secciones en la Fase 2 | Aceptada | 2026-11-10 | Gitea \#19 (histórico) |
| [0082](0082-busqueda-federada-en-v1.md) | Búsqueda federada en v1: varios vaults en una sola lista ordenada por relevancia | Aceptada | 2026-11-10 | Gitea \#19 (histórico) |
| [0083](0083-motor-lexico-sqlite-fts5.md) | Motor léxico SQLite FTS5, con normalización y *stemming* por idioma, y consulta con términos en O | Aceptada | 2026-11-10 | Gitea \#19 (histórico) |
| [0084](0084-indice-por-vault-y-reindexado-incremental.md) | Un índice por vault en `.kb/search.db`, actualizado por diferencias de git antes de responder | Aceptada | 2026-11-10 | Gitea \#19 (histórico) |
| [0085](0085-blazor-servidor-interactivo.md) | La web usa Blazor en modo servidor interactivo; el inicio de sesión, renderizado estático | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0086](0086-editor-markdown-con-vista-previa.md) | Las páginas se editan en un editor de texto markdown con vista previa; sin WYSIWYG en v1 | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0087](0087-frontmatter-en-formulario.md) | El frontmatter se edita en un formulario generado a partir de su esquema | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0088](0088-guardar-con-version-base-y-resolver-en-el-editor.md) | La web guarda sobre la versión base y, si la página cambió, se resuelve en el editor | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0089](0089-grafo-local-por-defecto.md) | Grafo local por defecto y grafo de vault con filtros y un límite de nodos | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0090](0090-lectura-en-movil-edicion-en-escritorio.md) | Las vistas de lectura se adaptan al móvil; la edición se diseña para escritorio | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0091](0091-interfaz-en-castellano-e-ingles.md) | La interfaz de la web está en castellano y en inglés | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0092](0092-visor-de-fuentes.md) | El visor de fuentes muestra el texto extraído, las imágenes y los PDF con PDF.js | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0093](0093-markdown-commonmark-con-gfm.md) | Markdown: CommonMark con tablas, tachado, listas de tareas, autoenlaces y notas al pie | Aceptada | 2026-11-10 | Gitea \#20 (histórico) |
| [0094](0094-csp-con-atributos-style.md) | La política de seguridad de contenidos admite atributos `style`, pero no elementos `<style>` ni scripts en línea | Sustituida por ADR-0120 | 2026-11-10 | Gitea \#20 (histórico) |
| [0095](0095-volumenes-objetivo-y-hardware-de-referencia.md) | Volúmenes objetivo de 5 000 páginas por vault y 20 000 por instalación, medidos en un mini PC x86 de 4 núcleos y 8 GB | Aceptada | 2026-11-10 | Gitea \#21 (histórico) |
| [0096](0096-senales-de-escala-medidas-por-el-sistema.md) | El sistema mide las señales de escala con umbrales fijos y las muestra; el propietario decide la palanca | Aceptada | 2026-11-10 | Gitea \#21 (histórico) |
| [0097](0097-presupuesto-de-contexto-en-caracteres.md) | El coste de las operaciones con LLM se acota con presupuestos de caracteres servidos por MCP | Aceptada | 2026-11-10 | Gitea \#21 (histórico) |
| [0098](0098-degradacion-parcial-y-reserva-de-disco.md) | Ante un fallo, el servicio degrada solo la parte afectada; con poco disco deja de escribir y sigue leyendo | Aceptada | 2026-11-10 | Gitea \#21 (histórico) |
| [0099](0099-copias-del-estado-por-el-sistema.md) | El contenido se protege con las copias de Gitea; el sistema copia cada día la base del estado | Sustituida por ADR-0116 | 2026-11-10 | Gitea \#21 (histórico) |
| [0100](0100-observabilidad-con-registros-y-pagina-de-estado.md) | Observabilidad con registros estructurados, una traza por operación y una página de estado en la web | Aceptada | 2026-11-10 | Gitea \#21 (histórico) |
| [0101](0101-plataformas-soportadas.md) | El servicio corre en Linux x86-64 en contenedor; el proceso MCP, en Windows, macOS y Linux | Aceptada | 2026-11-10 | Gitea \#21 (histórico) |
| [0102](0102-estrategia-de-pruebas.md) | Pruebas automatizadas por requisito, con vaults de ejemplo y pruebas de rendimiento y de restauración | Aceptada | 2026-11-10 | Gitea \#21 (histórico) |
| [0103](0103-imagen-unica-del-servicio.md) | El servicio se distribuye como una única imagen de contenedor, con git, git-lfs y el auxiliar de Mermaid dentro | Aceptada | 2026-11-10 | Gitea \#22 (histórico) |
| [0104](0104-certificado-aportado-y-proxy-opcional.md) | El certificado TLS lo aporta el propietario y se recarga sin reiniciar; un proxy inverso es opcional | Aceptada | 2026-11-10 | Gitea \#22 (histórico) |
| [0105](0105-configuracion-en-fichero-y-entorno.md) | La configuración va en `settings.yaml`, con variables de entorno que la sobrescriben; `repos.yaml` se aplica en caliente | Aceptada | 2026-11-10 | Gitea \#22 (histórico) |
| [0106](0106-proceso-mcp-autocontenido-servido-por-el-servicio.md) | El proceso MCP se distribuye como un ejecutable autocontenido que se descarga del propio servicio | Aceptada | 2026-11-10 | Gitea \#22 (histórico) |
| [0107](0107-actualizaciones-con-migracion-automatica.md) | Al actualizar, el servicio migra su estado solo, tras copiarlo, y no admite volver atrás sin restaurar la copia | Aceptada | 2026-11-10 | Gitea \#22 (histórico) |
| [0108](0108-sincronizacion-por-sondeo.md) | La sincronización con Gitea se hace por sondeo cada minuto y publicando tras cada commit, sin *webhooks* en v1 | Sustituida por ADR-0116 | 2026-11-10 | Gitea \#17 (histórico) |
| [0109](0109-integracion-lineal-sobre-el-remoto.md) | Los cambios del remoto se integran con historia lineal: avance rápido o reaplicando los commits sin publicar, nunca con *merge* ni *push* forzado | Aceptada | 2026-11-10 | Gitea \#17 (histórico) |
| [0110](0110-conflictos-por-fichero-y-por-operacion.md) | Un conflicto es un mismo fichero cambiado por los dos lados; agrupa la operación entera y no se combina solo dentro de un fichero | Aceptada | 2026-11-10 | Gitea \#17 (histórico) |
| [0111](0111-version-del-vault-es-un-commit.md) | La versión de un vault es el commit del clon; una versión que el sistema no conoce se trata como superada | Aceptada | 2026-11-10 | Gitea \#17 (histórico) |
| [0112](0112-autoria-con-trailers.md) | La autoría va en el autor del commit y en *trailers* `S-Brain-*`, que son la fuente de verdad; un commit sin *trailers* es del propietario | Aceptada | 2026-11-10 | Gitea \#17 (histórico) |
| [0113](0113-remoto-no-disponible-escrituras-locales.md) | Con el remoto caído, el servicio sigue aceptando escrituras y las publica cuando vuelve | Aceptada | 2026-11-10 | Gitea \#17 (histórico) |
| [0114](0114-roadmap-v0-incluida-en-v1.md) | El roadmap tiene una entrega v0 incluida en v1, que es el producto completo; lo `Futuro` no tiene compromiso | Aceptada; sustituida en parte por ADR-0126 | 2026-11-10 | Gitea \#23 (histórico) |
| [0115](0115-alcance-de-v0.md) | v0 recorre el ciclo completo de la wiki con los formatos definitivos; propuestas, renombrar, borrar, retirar, lint semántico, revisión y objetivos de rendimiento quedan para v1 | Aceptada | 2026-11-10 | Gitea \#23 (histórico) |
| [0116](0116-github-como-remoto-de-contenido.md) | GitHub como proveedor de repositorios de contenido en v1 | Aceptada; sustituida en parte por ADR-0123 | 2026-12-04 | Migración pública a GitHub |
| [0117](0117-ambito-integro-en-mensajes-de-commit.md) | Preservar el ámbito al truncar la primera línea de un mensaje de commit | Propuesta | 2026-12-05 | #15 |
| [0118](0118-versionado-independiente-de-la-api-http.md) | Versionado independiente de la API HTTP y entrega incremental | Aceptada | 2026-12-05 | #16 |
| [0119](0119-ph4blazor-como-libreria-de-componentes.md) | La web se construye con Ph4Blazor, consumido solo desde nuget.org con licencia MIT y tema Bootstrap | Aceptada | 2026-12-05 | #39 |
| [0120](0120-csp-propia-del-documento-de-render-de-mermaid.md) | El documento aislado de render de Mermaid tiene su propia política de seguridad de contenidos | Sustituida por ADR-0121 | 2026-12-06 | #42 |
| [0121](0121-render-de-mermaid-con-el-componente-de-ph4blazor.md) | La web dibuja Mermaid con el componente de Ph4Blazor y filtra la configuración de cada bloque | Aceptada | 2026-12-06 | #42 |
| [0122](0122-aplicar-repos-yaml-en-caliente.md) | Los cambios de `repos.yaml` se aplican releyendo el fichero, y un repositorio retirado conserva su clon | Propuesta | 2026-12-27 | #75 |
| [0123](0123-gitea-como-proveedor-de-contenido.md) | Los repositorios de contenido pueden estar en GitHub o en Gitea, siempre por SSH o HTTPS verificado | Aceptada | 2026-12-29 | #92 |
| [0124](0124-estilo-y-navegacion-de-la-web.md) | Estilo «tinta y marcador» y navegación centrada en el contenido, con los avisos en una campana | Aceptada | 2026-12-29 | #96 |
| [0125](0125-pagina-de-entrada-en-vault-yaml.md) | La página de entrada de un vault se declara en la clave opcional `home` de `vault.yaml` | Aceptada | 2026-12-29 | #96 |
| [0126](0126-version-1-1-para-el-rediseno-de-la-web.md) | El roadmap añade la versión v1.1, con el rediseño de la web | Aceptada | 2026-12-29 | #96 |
