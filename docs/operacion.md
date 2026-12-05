# Operación de v0

Este procedimiento aplica al contenedor único de S-Brain. El contenido de los
repositorios vive en GitHub; `/data` contiene clones y estado reconstruible,
`/backups` contiene únicamente copias verificadas de SQLite y `/run/secrets`
contiene secretos montados en solo lectura.

## Despliegue seguro

1. Prepare `/config/settings.yaml`, `/config/repos.yaml` y
   `/config/known_hosts`.
2. Monte `/run/secrets/tls.crt` y `/run/secrets/tls.key` para HTTPS. HTTPS es
   el modo por defecto. No exponga el puerto HTTPS a Internet.
3. Monte las credenciales con los nombres `git-<nombre>.key` o
   `git-<nombre>.token`.
4. Monte volúmenes independientes en `/data` y `/backups`.
5. Ejecute `docker compose up -d` y espere a que la comprobación de salud
   indique que el servicio está listo.

HTTP plano solo puede habilitarse con `server.allow_http: true` en
`settings.yaml`. Debe considerarse una excepción explícita de laboratorio o
LAN aislada; la web muestra el aviso de transporte inseguro.

La contraseña inicial y los restablecimientos se hacen dentro del contenedor:

```sh
docker compose exec s-brain sbrain password set
```

La contraseña se introduce dos veces por entrada estándar. No se acepta como
argumento ni se registra.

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

No restaure `/run/secrets` dentro de `/data` ni de `/backups`.

## Retirada y bundles

Antes de retirar un repositorio con commits locales pendientes, solicite el
bundle desde la operación de administración. S-Brain conserva el resultado en:

```text
/data/bundles/<id>-<AAAAMMDD-hhmmss>.bundle
```

El bundle no forma parte del contenido del vault y no se elimina con la
retirada. Para recuperarlo en un clon vacío:

```sh
git clone <repositorio-remoto> recuperado
cd recuperado
git fetch /data/bundles/<id>-<AAAAMMDD-hhmmss>.bundle \
  refs/heads/main:refs/remotes/recovery/main
git log --oneline recovery/main
```

## Actualización y parada

Actualice cambiando la etiqueta versionada de la imagen en `compose.yaml` y
ejecutando `docker compose up -d --remove-orphans`. No use `latest`.

Para una parada ordenada:

```sh
docker compose stop s-brain
```

Docker concede 30 segundos para terminar operaciones, detener auxiliares y
cerrar SQLite.
