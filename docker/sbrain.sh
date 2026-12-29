#!/bin/sh
# Órdenes de administración, dentro del contenedor: docker compose exec s-brain sbrain password set
set -eu

if [ "${1:-}" != "password" ]; then
  echo "Uso: sbrain password set" >&2
  exit 2
fi
exec dotnet /app/SBrain.Service.dll "$@"
