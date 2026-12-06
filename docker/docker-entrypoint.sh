#!/bin/sh
set -eu

if [ ! -d /data/repos/demo/.git ]; then
  mkdir -p /data/repos/demo
  cp -a /demo-source/. /data/repos/demo/
  # El repositorio S-Brain no usa Git LFS: las reglas LFS del vault de demostración se guardan
  # con otro nombre y se activan aquí, en el repositorio de contenido (BIN-005).
  mv /data/repos/demo/gitattributes.demo /data/repos/demo/.gitattributes
  git -C /data/repos/demo init -q -b main
  git -C /data/repos/demo lfs install --local >/dev/null
  git -C /data/repos/demo config user.name "S-Brain Demo"
  git -C /data/repos/demo config user.email "demo@s-brain.invalid"
  git -C /data/repos/demo add .
  git -C /data/repos/demo commit -q -m "demo: vault inicial"
fi
git -C /data/repos/demo symbolic-ref HEAD refs/heads/main
git -C /data/repos/demo branch -M main >/dev/null 2>&1 || true
git -C /data/repos/demo remote get-url origin >/dev/null 2>&1 ||
  git -C /data/repos/demo remote add origin https://example.invalid/demo-vault.git
git -C /data/repos/demo update-ref refs/remotes/origin/main HEAD
git -C /data/repos/demo branch --set-upstream-to=origin/main main >/dev/null 2>&1 || true

password="$(cat /run/secrets/owner-password)"
printf '%s\n%s\n' "$password" "$password" |
  dotnet /app/SBrain.Service.dll password set

exec dotnet /app/SBrain.Service.dll
