#!/usr/bin/env bash
# Sichert den aktuellen Upload-Stand des Test-Containers in docker/uploads-seed/
set -euo pipefail

CONTAINER="larp-art-web-api-1"
SEED_DIR="$(dirname "$0")/../docker/uploads-seed"

echo "Kopiere Uploads aus $CONTAINER ..."
mkdir -p "$SEED_DIR"
docker cp "$CONTAINER:/app/uploads/." "$SEED_DIR/"
echo "Fertig. Dateien in $SEED_DIR"
echo "Jetzt committen: git add docker/uploads-seed && git commit -m 'chore: update uploads seed'"
