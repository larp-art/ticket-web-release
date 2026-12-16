#!/usr/bin/env bash
# Spielt gesicherte Uploads in den laufenden Test-Container ein
set -euo pipefail

CONTAINER="larp-art-web-api-1"
SEED_DIR="$(dirname "$0")/../docker/uploads-seed"

if [ ! -d "$SEED_DIR" ] || [ -z "$(ls -A "$SEED_DIR" 2>/dev/null)" ]; then
  echo "Kein Seed vorhanden in $SEED_DIR — nichts zu tun."
  exit 0
fi

echo "Kopiere Uploads in $CONTAINER ..."
docker cp "$SEED_DIR/." "$CONTAINER:/app/uploads/"
echo "Fertig."
