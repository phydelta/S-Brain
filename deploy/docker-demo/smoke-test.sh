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

echo "== Imagen sin credenciales de NuGet"
image="$("${compose[@]}" images -q s-brain | head -n 1)"
found="$(docker run --rm --entrypoint sh "$image" -c \
  'find / -xdev \( -iname nuget.config -o -iname "*.nupkg" -o -path "*/.nuget/*" \) 2>/dev/null | head -n 5')"
[ -z "$found" ] || fail "la imagen contiene configuración o caché de NuGet: $found"

echo "Prueba de humo correcta"
