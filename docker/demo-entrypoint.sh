#!/bin/sh
# Punto de entrada de la demostración: siembra el vault de ejemplo y fija la contraseña pública.
set -eu

if [ ! -d /data/repos/demo/.git ]; then
  # Se siembra en un directorio temporal y se renombra al final: si el primer arranque se
  # interrumpe a medias, el siguiente vuelve a empezar desde cero.
  rm -rf /data/repos/demo /data/repos/.demo-seed
  mkdir -p /data/repos/.demo-seed
  cp -a /demo-source/. /data/repos/.demo-seed/
  # En un subshell, para no cambiar el directorio de trabajo del servicio (raíz de contenido /app).
  (
    cd /data/repos/.demo-seed
    # El repositorio S-Brain no usa Git LFS: las reglas LFS del vault de demostración se guardan
    # con otro nombre y se activan aquí, en el repositorio de contenido (BIN-005).
    mv gitattributes.demo .gitattributes
    git init -q -b main
    git lfs install --local >/dev/null
    git config user.name "S-Brain Demo"
    git config user.email "demo@s-brain.invalid"
    # Clon recién creado: si /data tiene una copia restaurada del estado, el servicio la ajusta a él.
    git config s-brain.new true
    git add .
    git commit -q -m "demo: vault inicial"
  )
  mv /data/repos/.demo-seed /data/repos/demo
fi
git -C /data/repos/demo symbolic-ref HEAD refs/heads/main
git -C /data/repos/demo branch -M main >/dev/null 2>&1 || true
git -C /data/repos/demo remote get-url origin >/dev/null 2>&1 ||
  git -C /data/repos/demo remote add origin https://example.invalid/demo-vault.git
git -C /data/repos/demo update-ref refs/remotes/origin/main HEAD
git -C /data/repos/demo branch --set-upstream-to=origin/main main >/dev/null 2>&1 || true

cat >&2 <<'AVISO'
AVISO: esta es la demostración de S-Brain. La contraseña del propietario viene de
deploy/docker-demo/owner-password.txt, que es pública. Úsala solo en esta máquina y
nunca con datos reales; en un despliegue real, sigue docs/operacion.md.
AVISO

password="$(cat /run/secrets/owner-password)"
printf '%s\n%s\n' "$password" "$password" | sbrain password set

exec dotnet /app/SBrain.Service.dll
