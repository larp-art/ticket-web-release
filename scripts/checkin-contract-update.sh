#!/usr/bin/env bash
# Versionsvertrag der Check-In-API mit der Check-In-App aktualisieren (docs/checkin-api.lock, CheckInApiContract).
#
#   scripts/checkin-contract-update.sh          Prüfsumme erneuern — Änderung ist abwärtskompatibel, die App muss nichts tun
#   scripts/checkin-contract-update.sh --bump   Vertragsnummer erhöhen — die App muss angepasst werden; Apps mit der alten
#                                               Nummer zeigen dann "Update nötig". Erst die neue App veröffentlichen
#                                               (Larp-Art-Desktop, docs/release.md), dann dieses System ausrollen.
#
# Die kleinste angenommene App-Version (MinAppVersion) steht in src/LarpArt.Api/Services/CheckInApiContract.cs und wird dort
# von Hand geändert; danach dieses Skript ausführen. Danach docs/checkin-api.lock (und ggf. CheckInApiContract.cs) committen.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
contract=src/LarpArt.Api/Services/CheckInApiContract.cs

if [ "${1:-}" = "--bump" ]; then
    current="$(sed -n 's/.*public const int Version = \([0-9][0-9]*\);.*/\1/p' "$contract")"
    [ -n "$current" ] || { echo "Vertragsnummer in $contract nicht gefunden." >&2; exit 1; }
    next=$((current + 1))
    sed -i "s/public const int Version = $current;/public const int Version = $next;/" "$contract"
    echo "Vertragsnummer $current → $next"
elif [ -n "${1:-}" ]; then
    echo "Unbekannte Option: $1 (nur --bump)" >&2; exit 1
fi

CHECKIN_CONTRACT_WRITE=1 dotnet test tests/LarpArt.Tests/LarpArt.Tests.csproj \
    --filter "FullyQualifiedName~CheckInContractTests.Lock_file_matches_contract" --nologo -v q
echo
cat docs/checkin-api.lock
