# Manual de operación

Este procedimiento aplica al contenedor único de S-Brain. El contenido de los
repositorios vive en GitHub o Gitea; `/data` contiene clones y estado reconstruible,
`/backups` contiene únicamente copias verificadas de SQLite y `/run/secrets`
contiene secretos montados en solo lectura.

## Demostración local

`compose.yaml` y `deploy/docker-demo` forman una demostración de una sola
orden con el vault de ejemplo «Huerto urbano». La activa el punto de entrada
`sbrain-demo`, que solo indica ese `compose.yaml`. **No es un despliegue real**:
usa HTTP sin cifrar, una contraseña pública y un remoto ficticio con el que
la sincronización no puede completarse.

- **Requisitos:** Docker con Compose v2 (la prueba de humo usa
  `up --wait --wait-timeout`) y el puerto 8080 libre (o otro, con
  `SBRAIN_DEMO_PORT`). La construcción restaura los paquetes desde nuget.org
  sin credenciales (ADR-0119).
- **Arranque:** `docker compose up --build`, o con `-d` para dejarlo en
  segundo plano. En el primer arranque, el contenedor copia el vault de ejemplo
  en el volumen `sbrain-data` y lo confirma como repositorio git; en los
  siguientes lo conserva tal como esté, con los cambios hechos desde la web.
- **Acceso:** `http://localhost:8080` y la contraseña de
  `deploy/docker-demo/owner-password.txt`. El contenedor la fija en cada
  arranque, así que un cambio hecho con `sbrain password set` se pierde al
  reiniciar, y avisa en el log de que es solo para demostración. El puerto solo
  se publica en `127.0.0.1`.
- **Reinicio:** `docker compose restart s-brain`. Los datos se conservan, pero
  la sesión del propietario se cierra porque la contraseña se vuelve a fijar.
- **Borrado:** `docker compose down -v` elimina el contenedor y los volúmenes
  `sbrain-data` y `sbrain-backups`; el siguiente arranque vuelve a sembrar el
  vault de ejemplo desde cero.
- **Prueba de humo:** `deploy/docker-demo/smoke-test.sh` (bash; en Windows,
  Git Bash) construye la imagen y la arranca con un proyecto y volúmenes
  propios en el puerto 18080. Comprueba `/api/v1/status`, inicia sesión y lee
  una página con diagramas Mermaid, descarga los ejecutables de `sbrain-mcp`, comprueba con él un token
  válido y otro revocado, y verifica que la imagen no contiene
  configuración ni caché de NuGet. También cambia la contraseña con
  `sbrain password set`, con la entrada redirigida y en una terminal, y arranca el Compose de
  referencia para comprobar que no siembra la demostración. Al terminar lo elimina todo. El workflow
  **PR validation** la ejecuta en cada pull request.

El contenedor de la demo tiene el sistema de ficheros de solo lectura,
`cap_drop: ALL` y `no-new-privileges`. Mermaid se valida en el contenedor con
el Node.js de la imagen y el navegador lo dibuja con los recursos que sirve el
propio servicio, sin red externa.

## Despliegue seguro

La imagen arranca solo el servicio: no crea ningún vault ni fija ninguna
contraseña. El fichero de referencia es
[`deploy/docker-compose.yml`](../deploy/docker-compose.yml).

1. **Construya la imagen** desde el código de la versión que va a instalar:

   ```sh
   docker build -t sbrain:1.0.0 .
   ```

2. **Prepare la carpeta de la instalación** con una copia de
   `deploy/docker-compose.yml` y dos carpetas:

   ```text
   docker-compose.yml
   config/repos.yaml        repositorios de contenido
   config/known_hosts       claves de los servidores SSH, si usa SSH
   config/settings.yaml     opcional; sin él rigen los valores por defecto
   secrets/tls.crt          certificado, con su cadena intermedia
   secrets/tls.key          clave privada
   secrets/git-default.key  credencial git, o git-default.token con HTTPS
   ```

   `config/repos.yaml` indica al menos un repositorio de GitHub o Gitea. Debe existir y tener
   algún commit en la rama indicada: si está vacío, no se puede clonar.

   ```yaml
   version: 1
   repos:
     - id: personal
       provider: github
       remote: git@github.com:usuario/mi-vault.git
       branch: main
   ```

   Para uno de Gitea, use `provider: gitea` y lea [Gitea](#gitea).

3. **Prepare el certificado.** HTTPS es el modo por defecto. Los dos ficheros van
   en PEM y la clave, sin contraseña. El servicio los vuelve a leer en menos de un
   minuto cuando cambian, sin reiniciar. No exponga el puerto HTTPS a Internet.
4. **Prepare las credenciales git** como se explica en
   [Credenciales git](#credenciales-git). Deben tener permiso de escritura; en
   GitHub, una *deploy key* es de solo lectura si no se marca lo contrario.
5. **Dé permiso de lectura** sobre las dos carpetas al usuario del contenedor,
   `10001`. En Linux:

   ```sh
   sudo chown -R 10001 config secrets
   sudo chmod -R u=rX,go= secrets
   ```

6. **Arranque** y espere a que el contenedor esté sano:

   ```sh
   docker compose up -d --wait
   ```

   Con `/data` vacío, el servicio clona los repositorios de `repos.yaml`.
7. **Fije la contraseña** como se indica a continuación y abra
   `https://<servidor>:8443`. Para usar otro puerto, defina `SBRAIN_HTTPS_PORT`.
   Si el repositorio aún no tiene ningún vault, créelo desde la web.
8. **Conecte Claude Code** como se explica en [Conectar Claude Code](#conectar-claude-code).

El Compose de referencia guarda las copias en un volumen de Docker. Es mejor
ponerlas en otro disco, en una carpeta en la que pueda escribir el usuario `10001`.

HTTP plano solo puede habilitarse con `server.allow_http: true` en
`settings.yaml`. Debe considerarse una excepción explícita de laboratorio o
LAN aislada; la web muestra el aviso de transporte inseguro. El servicio pasa a
escuchar solo en el 8080: sustituya `8443` por `8080` en los puertos de su Compose.

La contraseña inicial y los restablecimientos se hacen dentro del contenedor:

```sh
docker compose exec s-brain sbrain password set
```

La orden pide la contraseña dos veces sin mostrarla, exige al menos 12
caracteres y cierra las sesiones abiertas. No hace falta detener el servicio. La
contraseña no se acepta como argumento ni se registra. Desde un script, pase la
contraseña en dos líneas por la entrada estándar, con `docker compose exec -T`.

### Conectar Claude Code

Claude Code usa S-Brain a través de `sbrain-mcp`, un proceso local que se conecta
al servicio con un token de API. La imagen incluye el ejecutable de su misma
versión para Windows, macOS y Linux, en x64 y arm64; no necesita .NET.

1. En la web, abra **Tokens de API**, escriba un nombre (por ejemplo, `portatil`),
   elija la caducidad y emita el token. Use uno por equipo. El nombre aparece como
   autor de los cambios del agente y no se puede reutilizar, ni después de revocarlo.
2. Copie el token: solo se muestra esa vez.
3. Elija la plataforma y siga los pasos que aparecen debajo, con las órdenes
   exactas: descargar el ejecutable y comprobar su SHA-256, crear `mcp.yaml`,
   guardar el token, ejecutar `sbrain-mcp check` y registrarlo con
   `claude mcp add`.

| | Ejecutable | `mcp.yaml` y `token` |
|---|---|---|
| Windows | `%LOCALAPPDATA%\Programs\S-Brain\` | `%APPDATA%\S-Brain\` |
| macOS | `~/.local/bin/` | `~/Library/Application Support/S-Brain/` |
| Linux | `~/.local/bin/` | `$XDG_CONFIG_HOME/s-brain/` (`~/.config/s-brain/`) |

- **Certificado de una autoridad propia:** copie el certificado de la autoridad a
  la carpeta de `mcp.yaml` y añada `ca_file: "ca.pem"`. No hay ninguna opción para
  desactivar la verificación.
- **Carpetas locales:** limite las que puede leer y escribir el proceso con
  `allowed_read_dirs` y `allowed_write_dirs`. Todas las claves están en el
  [README de `sbrain-mcp`](../src/SBrain.Mcp/README.md#configuración).
- **macOS:** el ejecutable no lleva la firma de un desarrollador identificado; una
  de las órdenes le quita la marca de cuarentena.
- **Cambiar de token:** emita otro, repita solo el paso de guardarlo y revoque el
  anterior.
- **Revocar:** en la misma vista. Tiene efecto inmediato y no se puede deshacer.
- **Actualizar:** tras actualizar el servicio, cierre Claude Code, descargue el
  ejecutable nuevo al final de la misma vista y sustituya el anterior en la carpeta
  de la tabla. No hace falta otro token. En Windows, ejecute después `Unblock-File`
  sobre él; en Linux y macOS, `chmod 755`, y en macOS, además,
  `xattr -d com.apple.quarantine`.

### Redes permitidas

El servicio rechaza con un 403, sin procesarlas, las peticiones que llegan de
fuera de las redes permitidas, y lo anota en su registro. Se configura en
`settings.yaml` y se aplica al reiniciar:

```yaml
network:
  allowed: [192.168.1.0/24, "fd00:1234::/64"]
  trusted_proxies: [192.168.1.5]
```

- **`allowed`:** redes CIDR o direcciones sueltas. La lista sustituye a la de por
  defecto: *loopback*, las privadas (`10.0.0.0/8`, `172.16.0.0/12`,
  `192.168.0.0/16`, `fc00::/7`), las de enlace local y `100.64.0.0/10`. La
  comprobación de salud de la imagen funciona aunque no incluya *loopback*.
- **`trusted_proxies`:** proxies inversos de los que se acepta `X-Forwarded-For`;
  por defecto, ninguno. Si la conexión llega de uno, cuenta como origen la última
  dirección de la cabecera que no sea de otro proxy de la lista. En los demás
  casos la cabecera se ignora. Indique solo la dirección del proxy: quien esté en
  esta lista puede hacerse pasar por cualquier origen.

Configure el proxy para que se conecte al servicio por HTTPS y conserve la
cabecera `Host`. Con un proxy que termine TLS y se conecte por HTTP, el servicio
rechaza hoy el inicio de sesión, porque el origen `https://` del navegador no
coincide con el suyo.

La misma dirección sirve para limitar los intentos de inicio de sesión.

**Con Docker, el servicio puede no ver la dirección real.** En Linux, un puerto
publicado conserva normalmente la del cliente. Con Docker Desktop, con Docker sin
privilegios o al entrar por IPv6 a un contenedor que solo tiene IPv4, Docker la
traduce y el servicio ve la puerta de enlace de su red, que es privada y está
permitida por defecto. Entonces el filtro no distingue a los clientes y todos
comparten el límite de intentos: restrinja el acceso con el cortafuegos del
anfitrión o publique el puerto solo en la interfaz de la LAN
(`"192.168.1.10:8443:8443"`). Para saber qué dirección ve, excluya la suya de
`allowed` y mire el aviso `Petición rechazada` en `docker compose logs s-brain`.

### Credenciales git

Cada repositorio usa la credencial que indica su campo `credential` en
`repos.yaml` o, si no lo tiene, la llamada `default`. La misma credencial sirve
para git y para Git LFS. Su fichero depende del protocolo del remoto:

| Remoto | Fichero en `/run/secrets` | Contenido |
|---|---|---|
| SSH (`ssh://git@github.com/…` o `git@github.com:…`) | `git-<nombre>.key` | Clave privada OpenSSH sin frase de paso |
| HTTPS (`https://github.com/…`) | `git-<nombre>.token` | Una línea `<usuario>:<token>` |
| Los dos, si el servidor usa una autoridad de certificación propia | `git-<nombre>.crt`, además del anterior | Certificado de la autoridad, en PEM |

No se admiten remotos `http://`.

- Si falta el fichero, no se puede leer, están a la vez el `.key` y
  el `.token`, no corresponde al protocolo o el `.crt` no es válido, el servicio no se conecta a ese remoto. Los demás repositorios no
  se ven afectados, y el que ya estaba clonado se sigue pudiendo leer y editar.
- El fichero se lee en cada conexión, así que la credencial se rota sin reiniciar
  el servicio. Si monta el fichero suelto, como hacen los *secrets* de Docker
  Compose, escriba el contenido nuevo en el mismo fichero o recree el contenedor:
  uno que se sustituye por otro no se ve desde dentro. Tras un fallo, el siguiente intento puede tardar hasta
  `sync.retry_max_seconds` (15 minutos por defecto).
- El fichero debe poder leerlo el usuario del contenedor, `10001`. SSH rechaza
  además una clave que sea de ese usuario y que otros puedan leer: use
  `chown 10001` y `chmod 400`.
- El token solo se envía al servidor del remoto configurado.

Con SSH, el servidor debe figurar en `/config/known_hosts`; una clave
desconocida o distinta impide la conexión. Obtenga las de GitHub de su
[documentación](https://docs.github.com/authentication/keeping-your-account-and-data-secure/githubs-ssh-key-fingerprints)
y no de la salida de `ssh-keyscan` sin contrastar.

### Gitea

Los repositorios pueden estar en un Gitea propio, con las mismas credenciales:

- **`ROOT_URL` de Gitea:** debe ser `https://` y accesible desde el servicio,
  también si el remoto usa SSH. Los objetos de Git LFS van siempre a esa
  dirección; si es `http://`, viajan sin cifrar.
- **Git LFS:** debe estar activado en el servidor (`LFS_START_SERVER = true`).
- **SSH:** una *deploy key* con acceso de escritura en cada repositorio, o una
  clave de una cuenta dedicada. Si el puerto no es el 22, use
  `ssh://git@gitea.example.com:2222/usuario/mi-vault.git`; en `known_hosts` el
  servidor figura como `[gitea.example.com]:2222`.
- **HTTPS:** un token de una cuenta dedicada, con permiso de lectura y escritura
  solo sobre repositorios (`write:repository`).
- **Autoridad propia:** si el certificado de Gitea no es de una autoridad pública,
  copie el de su autoridad a `git-<nombre>.crt`, también con SSH. Para git
  sustituye a las autoridades del sistema: use otra credencial para los
  repositorios de otros servidores. Si lo añade o lo quita con el repositorio ya en
  marcha, reinicie el servicio.
- **Cambio de protocolo:** pasar un repositorio ya clonado de HTTPS a SSH, o al
  revés, solo se reconoce como el mismo si los dos usan el puerto por defecto o
  el mismo puerto. Si no, use otro `id`.
- **Copia:** S-Brain no copia el contenido. Haga una copia de Gitea, con sus
  objetos LFS, fuera del equipo que lo aloja.

### Avisos de la instalación

La web muestra en todas las vistas, además del transporte inseguro:

- **Credencial git:** falta su fichero, no se puede leer, existen a la vez el
  `.key` y el `.token`, no corresponde al protocolo del remoto, no tiene el
  formato esperado, su `.crt` no es válido o el remoto la rechaza.
- **Repositorio no disponible:** entre otros motivos, la clave del servidor SSH
  no figura en `known_hosts` o no coincide, o no se puede verificar el
  certificado del servidor HTTPS.
- **Espacio libre:** por debajo de la reserva, el mayor de `storage.reserve_gib`
  (2 GiB por defecto) y `storage.reserve_percent` (5 % del volumen). Mientras
  dure, [no se admiten escrituras](#reserva-de-disco).
- **`repos.yaml` no válido:** el servicio sigue con la última configuración
  válida y el aviso desaparece al corregir el fichero.
- **Repositorio retirado:** tenía commits sin publicar. Vea
  [Cambios en repos.yaml](#cambios-en-reposyaml).
- **Certificado TLS:** caduca en menos de 30 días o ha caducado, o los ficheros
  nuevos no son válidos, no están vigentes o no se corresponden y se sigue con
  el anterior.
- **Copia del estado:** la última falló, tiene más de 48 horas o no se ha hecho
  ninguna.

### Reserva de disco

Con el volumen de `/data` por debajo de la reserva, el servicio sigue sirviendo
las lecturas y las búsquedas, pero no escribe en los repositorios ni en la base
del estado:

- La web, la API y MCP rechazan con `storage-full` (HTTP 507) guardar páginas,
  registrar fuentes, enviar, aprobar o rechazar propuestas, resolver conflictos,
  crear vaults, ejecutar el lint, emitir tokens y crear bundles a petición. Repetir una escritura ya
  confirmada con el mismo `request_id` devuelve su resultado.
- La sincronización se detiene: no llegan cambios del remoto ni se publican los
  commits pendientes, que se conservan. Tampoco se clona un repositorio nuevo.
- Sigue funcionando lo que exige el propio servicio: iniciar sesión, cambiar la
  contraseña, revocar tokens, la copia del estado, los índices de búsqueda, el
  bundle de un repositorio que se retira y las subidas temporales de la API, que
  se borran al usarlas o al cabo de una hora.

Libere espacio o amplíe el volumen. No hace falta reiniciar: las escrituras se
admiten en cuanto hay espacio, y la sincronización se reanuda en el siguiente
intento, como mucho `sync.interval_seconds` después (60 segundos por defecto).

## Página de entrada de un vault

La clave opcional `home` de `vault.yaml` declara por qué página se empieza a leer
el vault. Es el slug de una de sus páginas, sin carpeta ni prefijo de vault:

```yaml
version: 1
language: es
home: inicio
```

Al cambiar el slug de esa página, el sistema actualiza `home` en el mismo commit;
moverla de carpeta no cambia nada. Si la página no existe o su slug está
repetido, el vault sigue disponible y el lint avisa con `broken-home`. Un slug
que parece un número va entre comillas: `home: "2026"`.

`home` existe desde la 1.1. Un servicio anterior rechaza el `vault.yaml` que la
lleve y deja el vault no disponible: no la añada hasta que todas las
instalaciones que usan el repositorio estén en la 1.1, y quítela antes de volver
a una versión anterior.

## Propuestas de los agentes

La sección `policy` de `vault.yaml` decide qué escrituras de los agentes se
confirman (`direct`) y cuáles esperan una decisión del propietario (`propose`),
por operación y por tipo de página:

```yaml
policy:
  operations:
    ingest: propose
  page_types:
    synthesis: propose
```

Un cambio de la política vale para las peticiones siguientes, no para las
propuestas que ya existen. Los cambios de `vault.yaml` y `schema/AGENTS.md` que
pide un agente siempre son propuestas. Las escrituras del propietario en la web
no pasan por la política.

Las propuestas se deciden en la web, en **Propuestas**. Están en la base del
estado, no en el repositorio, y no caducan. Al aprobar una se vuelve a validar
sobre la versión actual; si alguno de sus ficheros ha cambiado, pasa a
**Conflictos**, donde resolverla la aprueba y descartarla la rechaza. Si el
repositorio de una propuesta no está disponible o se ha retirado, solo se puede
consultar y rechazar.

## Renombrar, borrar y retirar

El propietario lo hace en la web: **Renombrar o mover** y **Borrar** en la vista
de una página, y **Retirar** en la de una fuente o, para las imágenes, en
**Fuentes**. Los agentes usan `rename_page`, `delete_page` y `retire_source`.
Sin política propia en `vault.yaml`, los renombrados de los agentes se confirman
y los borrados y retiradas quedan como propuesta.

- **Renombrar** reescribe los enlaces y los `based_on` de todos los vaults, con
  un commit por repositorio. Los commits no son atómicos entre repositorios: si
  uno falla, el renombrado se mantiene, la respuesta avisa de los vaults que
  faltan y el lint señala sus enlaces rotos. Mover una página de carpeta no
  cambia ningún enlace. Si es la [página de entrada](#página-de-entrada-de-un-vault),
  cambiar su slug también actualiza `home` en `vault.yaml`.
- **Borrar** y **retirar** no tocan las páginas que hacen referencia: sus enlaces
  y citas quedan rotos. La web los muestra antes y pide escribir el nombre. A los
  agentes, la primera llamada solo les devuelve ese impacto y un token de un solo
  uso, válido 10 minutos y descartado al reiniciar el servicio; el agente debe
  enseñárselo al propietario antes de enviarlo.
- Mientras algún repositorio configurado no se pueda leer, ninguna de las tres
  operaciones se admite, porque no se conocen todas las referencias.
- Lo retirado de `raw/` sigue en el historial de git y en LFS. Su nombre no se
  puede volver a usar: registre la versión corregida con otro.

## Hallazgos y revisión

**Hallazgos** reúne los dos lints de la instalación:

- El **determinista** lo ejecuta el servicio después de cada cambio y de forma
  periódica. Un hallazgo desaparece al corregirlo. Si es intencionado,
  **Aceptar** añade una excepción con su motivo a `lint.exceptions` de
  `vault.yaml`, en un commit propio. Los errores no admiten excepción, y una
  excepción que ya no cubre nada se avisa como `unused-exception`:

  ```yaml
  lint:
    exceptions:
      - rule: broken-link
        path: wiki/plan.md
        item: presupuesto     # opcional; sin él, cubre todo el fichero
        reason: Se escribirá en otoño
  ```

- El **semántico** lo hace un agente con el prompt `lint`: contradicciones,
  afirmaciones superadas o citas que no corresponden a su fuente. El servicio
  solo admite las reglas del catálogo y no llama a ningún modelo. Sus hallazgos
  se resuelven, se descartan o se reabren en la web, y se marcan como
  desactualizados cuando cambia una de sus páginas. Están en la base del estado,
  no en el repositorio: entran en las copias de la instalación, pero no en un
  bundle.

Una página cuyo último cambio es de un agente aparece en **Sin revisar** hasta
que el propietario la edita, aprueba el cambio o la marca como revisada. Marcarla
crea un commit `review` sin cambios de ficheros: el estado sale del historial de
git y no se pierde al restaurar.

**Instalación** muestra las versiones, los repositorios y las búsquedas de los
últimos 30 días en cada vault: cuántas hubo y cuántas no encontraron nada. El
texto de las consultas no se guarda.

## Copias y restauración

La copia diaria de SQLite se genera a la hora `backup.time`, por defecto a las
03:00 UTC, y conserva `backup.keep` copias correctas. Una copia puede lanzarse
desde la administración web.

Para restaurar:

1. Detenga el contenedor sin conservar el volumen `/data`.
2. Prepare de nuevo `/config` y `/run/secrets`.
3. Cree `/data` vacío y copie la última copia válida de `/backups` a
   `/data/state.db`.
4. Arranque exactamente la misma versión o una posterior compatible.
5. Compruebe `/api/v1/status`, los repositorios y los índices.

El servicio vuelve a clonar los repositorios de `repos.yaml` y reconstruye los
índices sin más intervención. Conserva los conflictos abiertos de la copia. Los
commits que no se habían publicado en el remoto se pierden; si uno de ellos
resolvía un conflicto, el conflicto vuelve a quedar abierto. También aparecen
abiertos los que se resolvieron después de hacer la copia: compruebe la versión
actual antes de volver a resolverlos.

Con las propuestas pasa lo mismo: una propuesta aprobada cuyo commit no se había
publicado vuelve a estar pendiente, y las que se decidieron después de hacer la
copia aparecen sin decidir. Aprobar otra vez una que ya está en el remoto no la
duplica: pasa a conflicto o se avisa de que ya no es válida, y se puede rechazar.

Si la historia del remoto se reescribió después de la copia, el servicio parte de
la historia actual del remoto y no detiene la sincronización.

No restaure `/run/secrets` dentro de `/data` ni de `/backups`.

## Cambios en repos.yaml

El servicio aplica los cambios de `repos.yaml` en menos de un minuto, sin
reiniciar. Los vaults de los demás repositorios se siguen sirviendo, pero la
búsqueda en todos los vaults a la vez no está disponible hasta que termina de
clonarse el nuevo. Si monta el fichero
suelto, escriba el contenido nuevo en el mismo fichero, como con las
[credenciales git](#credenciales-git).

- **Añadir:** el servicio clona el repositorio y sirve sus vaults.
- **Cambiar la credencial o el protocolo del remoto** (de HTTPS a SSH, por
  ejemplo): el servicio sigue con el mismo clon.
- **Cambiar de repositorio remoto o de rama:** use otro `id`. Con el mismo, el
  repositorio queda no disponible hasta que recupere los valores anteriores.
- **Retirar:** el servicio deja de servir sus vaults y no toca el remoto. El clon
  se queda en `/data/repos/<id>`: al volver a añadir el repositorio con el mismo
  `id`, se recupera y publica lo que tuviera pendiente. No lo borre si piensa
  volver a usar ese `id`.

Si al retirarlo quedan commits sin publicar, el servicio los guarda en un bundle
y la web muestra un aviso con su ruta. El aviso desaparece al volver a añadir el
repositorio o al mover el bundle a otro sitio. Si quedan conflictos sin resolver,
la web también avisa: para resolverlos, vuelva a añadir el repositorio. El bundle no contiene los ficheros
de Git LFS ni los conflictos: los que no se hayan publicado solo están en `/data`.

## Bundles

S-Brain guarda los bundles en:

```text
/data/bundles/<id>-<AAAAMMDD-hhmmss>.bundle
```

El bundle no forma parte del contenido del vault y S-Brain nunca lo borra. Para recuperarlo en un clon vacío:

```sh
git clone <repositorio-remoto> recuperado
cd recuperado
git fetch /data/bundles/<id>-<AAAAMMDD-hhmmss>.bundle \
  refs/heads/main:refs/remotes/recovery/main
git log --oneline recovery/main
```

## Actualización y parada

Construya la imagen de la versión nueva, cambie su etiqueta en el
`docker-compose.yml` de la instalación y ejecute
`docker compose up -d --remove-orphans`. No use `latest`.

Las imágenes anteriores a la 1.0.0, incluida la 1.0.0-rc.1, arrancan la
demostración. Si sustituyó el punto de entrada en su Compose para evitarlo, ya
puede quitarlo.

Pasar de v0 a v1 no necesita migración: los vaults no cambian y la base del
estado se amplía al arrancar. Las páginas que los agentes escribieron con v0
aparecen como no revisadas. El contrato MCP es el 1.0 y solo añade herramientas,
el prompt `lint` y campos: un adaptador `sbrain-mcp` anterior sigue funcionando,
pero hay que actualizarlo para usar el lint semántico.

Pasar de v1 a v1.1 tampoco necesita migración. Antes de volver a una versión
anterior, quite la clave `home` de los `vault.yaml` que la lleven: esa versión no
la conoce y rechaza el vault.

Para una parada ordenada:

```sh
docker compose stop s-brain
```

Docker concede 30 segundos para terminar operaciones, detener auxiliares y
cerrar SQLite.
