#!/usr/bin/env bash
# Prueba de humo de la demostración Docker (#46): construye la imagen, arranca el contenedor con un
# proyecto y volúmenes propios, comprueba /api/v1/status, inicia sesión y lee una página con diagramas.
# Al terminar elimina el contenedor y sus volúmenes, también si falla.
#
#   deploy/docker-demo/smoke-test.sh            # puerto 18080
#   SBRAIN_DEMO_PORT=18081 deploy/docker-demo/smoke-test.sh
#   SMOKE_KEEP=1 deploy/docker-demo/smoke-test.sh   # deja el contenedor arrancado para revisarlo
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$root"

export SBRAIN_DEMO_PORT="${SBRAIN_DEMO_PORT:-18080}"
project="${SMOKE_PROJECT:-sbrain-smoke}"
base="http://127.0.0.1:${SBRAIN_DEMO_PORT}"
page="/vault/demo/page/flujo-del-compostaje"
work="$(mktemp -d)"
compose=(docker compose -p "$project")

fail() { echo "FALLO: $*" >&2; "${compose[@]}" logs --tail 80 >&2 || true; exit 1; }

cleanup() {
  if [ -f "$work/real/docker-compose.yml" ]; then
    (cd "$work/real" && docker compose -p "$project-real" down -v --remove-orphans >/dev/null 2>&1) || true
  fi
  rm -rf "$work"
  if [ "${SMOKE_KEEP:-0}" != "1" ]; then
    "${compose[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

echo "== Construcción y arranque (proyecto $project, puerto $SBRAIN_DEMO_PORT)"
"${compose[@]}" up -d --build --wait --wait-timeout 180 || fail "el contenedor no llega a estar sano"

echo "== Estado"
curl -fsS "$base/api/v1/status" -o "$work/status.json" || fail "/api/v1/status no responde"
grep -q '"ready":true' "$work/status.json" || fail "/api/v1/status no indica que esté listo: $(cat "$work/status.json")"

echo "== Inicio de sesión"
jar="$work/cookies.txt"
curl -fsS -c "$jar" -b "$jar" "$base/login" -o "$work/login.html" || fail "no se obtiene /login"
token="$(sed -n 's/.*name="__RequestVerificationToken" value="\([^"]*\)".*/\1/p' "$work/login.html" | head -n 1)"
[ -n "$token" ] || fail "/login no incluye el token antifalsificación"
location="$(curl -sS -o /dev/null -w '%{redirect_url}' -c "$jar" -b "$jar" \
  --data-urlencode "_handler=signin" \
  --data-urlencode "__RequestVerificationToken=$token" \
  --data-urlencode "Input.Password=$(tr -d '\r\n' < deploy/docker-demo/owner-password.txt)" \
  "$base/login")" || fail "no se puede enviar el formulario de inicio de sesión"
case "$location" in
  *"/login"*|"") fail "el inicio de sesión con la contraseña de demostración no se acepta ($location)" ;;
esac

echo "== Página con diagramas"
status="$(curl -sS -o "$work/page.html" -w '%{http_code}' -c "$jar" -b "$jar" "$base$page")" || fail "no se puede pedir $page"
[ "$status" = "200" ] || fail "$page devuelve $status"
grep -q 'p4b-mermaid' "$work/page.html" || fail "$page no incluye el diagrama Mermaid"
if grep -q 'sb-diagram-error' "$work/page.html"; then
  fail "$page muestra un diagrama no válido o sin validar en el contenedor"
fi
module="/_content/Phydelta.Ph4Blazor.Integrations.Diagrams/MermaidDiagram.razor.js"
curl -fsS -o /dev/null "$base$module" || fail "el servicio no sirve $module"

echo "== CSS aislado de los componentes"
sheet="$(grep -oE 'href="[^"]*SBrain\.Service[^"]*\.styles\.css"' "$work/login.html" | head -n 1 | cut -d'"' -f2 || true)"
[ -n "$sheet" ] || fail "/login no enlaza SBrain.Service.styles.css"
curl -fsS "$base/${sheet#/}" -o "$work/styles.css" || fail "el servicio no sirve $sheet"
imports="$(grep -oE "_content/[^'\"]+\.css" "$work/styles.css" || true)"
[ -n "$imports" ] || fail "$sheet no importa el CSS de los paquetes"
for import in $imports; do
  curl -fsS -o /dev/null "$base/$import" || fail "el servicio no sirve $import"
done

echo "== Token de API y proceso MCP"
curl -fsS -b "$jar" "$base/tokens" -o "$work/tokens.html" || fail "no se obtiene /tokens"
for rid in win-x64 win-arm64 osx-x64 osx-arm64 linux-x64 linux-arm64; do
  curl -fsS -b "$jar" "$base/owner/mcp/$rid" -o "$work/sbrain-mcp" || fail "no se descarga el proceso MCP de $rid"
  grep -q "$(sha256sum < "$work/sbrain-mcp" | cut -d' ' -f1)" "$work/tokens.html" || fail "/tokens no muestra el SHA-256 de $rid"
done
api_token="$(curl -fsS -b "$jar" -d name=humo -d expiry=30 "$base/owner/agents" | sed -n 's/.*"token":"\(sbk_[^"]*\)".*/\1/p')"
[ -n "$api_token" ] || fail "no se emite un token de API"
# El ejecutable de la imagen es el mismo que se descarga; se ejecuta dentro, donde siempre hay Linux.
mcp_check() {
  "${compose[@]}" exec -T -e SBRAIN_TOKEN="$api_token" s-brain sh -c '
    printf "service_url: http://127.0.0.1:8080\nallow_http: true\n" > /tmp/mcp.yaml
    case "$(uname -m)" in aarch64) rid=linux-arm64 ;; *) rid=linux-x64 ;; esac
    "/app/mcp/$rid/sbrain-mcp" check --config /tmp/mcp.yaml' > "$work/check.txt" 2>&1
}
mcp_check || fail "sbrain-mcp check falla con un token válido: $(cat "$work/check.txt")"
curl -fsS -b "$jar" -X POST "$base/owner/agents/humo/revoke" || fail "no se revoca el token"
if mcp_check; then fail "sbrain-mcp check acepta un token revocado"; fi
grep -q '\[FALLO\] Token' "$work/check.txt" || fail "check no señala el token revocado: $(cat "$work/check.txt")"

echo "== Orden sbrain password set"
# Inicia sesión desde cero con la contraseña $1; sin éxito, la redirección vuelve a /login.
can_sign_in() {
  local jar="$work/cookies-$RANDOM.txt" token location
  curl -fsS -c "$jar" "$base/login" -o "$work/again.html" || return 1
  token="$(sed -n 's/.*name="__RequestVerificationToken" value="\([^"]*\)".*/\1/p' "$work/again.html" | head -n 1)"
  location="$(curl -sS -o /dev/null -w '%{redirect_url}' -c "$jar" -b "$jar" \
    --data-urlencode "_handler=signin" --data-urlencode "__RequestVerificationToken=$token" \
    --data-urlencode "Input.Password=$1" "$base/login")" || return 1
  case "$location" in *"/login"*|"") return 1 ;; esac
}
new="clave-de-humo-$$-larga"
if printf '%s\n%s\n' "$new" "otra-$new" | "${compose[@]}" exec -T s-brain sbrain password set 2> "$work/mismatch.txt"; then
  fail "sbrain password set acepta dos contraseñas distintas"
fi
grep -q 'no coinciden' "$work/mismatch.txt" || fail "mensaje inesperado: $(cat "$work/mismatch.txt")"
if grep -qE 'Exception|^ +at ' "$work/mismatch.txt"; then fail "sbrain password set muestra la traza de la excepción"; fi
for argument in "$new" "-p=$new"; do
  if "${compose[@]}" exec -T s-brain sbrain password set "$argument" < /dev/null > "$work/argument.txt" 2>&1; then
    fail "sbrain password set admite la contraseña como argumento"
  fi
  if grep -qF "$new" "$work/argument.txt"; then fail "sbrain password set muestra la contraseña del argumento"; fi
done
if can_sign_in "$new"; then fail "la contraseña ha cambiado sin deber hacerlo"; fi
printf '%s\n%s\n' "$new" "$new" | "${compose[@]}" exec -T s-brain sbrain password set ||
  fail "sbrain password set falla con el servicio en marcha"
can_sign_in "$new" || fail "no se puede iniciar sesión con la contraseña nueva"

# En una terminal (la crea «script»), la contraseña no aparece en la salida.
typed="$new-terminal"
{ sleep 3; printf '%s\r' "$typed"; sleep 1; printf '%s\r' "$typed"; sleep 3; } |
  "${compose[@]}" exec -T s-brain sh -c 'script -qec "sbrain password set" /dev/null' > "$work/terminal.txt" ||
  fail "sbrain password set falla en una terminal: $(cat "$work/terminal.txt")"
grep -q 'Repita' "$work/terminal.txt" || fail "sbrain password set no pide la contraseña: $(cat "$work/terminal.txt")"
if grep -qF "$new" "$work/terminal.txt"; then fail "la contraseña se muestra al escribirla"; fi
can_sign_in "$typed" || fail "no se puede iniciar sesión con la contraseña escrita en la terminal"

echo "== Imagen sin credenciales de NuGet"
image="$("${compose[@]}" images -q s-brain | head -n 1)"
found="$(docker run --rm --entrypoint sh "$image" -c \
  'find / -xdev \( -iname nuget.config -o -iname "*.nupkg" -o -path "*/.nuget/*" \) 2>/dev/null | head -n 5')"
[ -z "$found" ] || fail "la imagen contiene configuración o caché de NuGet: $found"

echo "== Compose de referencia, sin demostración"
real="$work/real"
https="https://127.0.0.1:${SMOKE_HTTPS_PORT:-18443}"
mkdir -p "$real/config" "$real/secrets"
sed "s|image: sbrain:.*|image: $image|" deploy/docker-compose.yml > "$real/docker-compose.yml"
cp deploy/docker-demo/config/repos.yaml "$real/config/"
cp deploy/docker-demo/git-default.token "$real/secrets/"
(cd "$real/secrets" && MSYS_NO_PATHCONV=1 openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj /CN=localhost \
  -keyout tls.key -out tls.crt 2>/dev/null) || fail "no se puede crear el certificado de prueba"
chmod -R a+rX "$work"
reference() { (cd "$real" && SBRAIN_HTTPS_PORT="${SMOKE_HTTPS_PORT:-18443}" docker compose -p "$project-real" "$@"); }
reference up -d --wait --wait-timeout 90 || { reference logs --tail 60 >&2; fail "el Compose de referencia no llega a estar sano"; }
curl -kfsS "$https/login" -o "$work/first.html" || fail "el Compose de referencia no sirve /login por HTTPS"
grep -q 'sbrain password set' "$work/first.html" || fail "el primer arranque no indica cómo fijar la contraseña"
if reference exec -T s-brain sh -c 'test -e /data/repos/demo/demo/vault.yaml'; then fail "la imagen siembra el vault de ejemplo"; fi
printf '%s\n%s\n' "$new" "$new" | reference exec -T s-brain sbrain password set || fail "no se puede fijar la primera contraseña"
curl -kfsS "$https/login" -o "$work/login-real.html" || fail "el Compose de referencia deja de servir /login"
grep -q 'type="password"' "$work/login-real.html" || fail "/login no ofrece el formulario tras fijar la contraseña"

echo "Prueba de humo correcta"
