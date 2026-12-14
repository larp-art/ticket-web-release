#!/usr/bin/env bash
# =================================================================
#  Datenbank einer Larp-Art-Instanz sichern — vor jedem Update und vor jedem Addon-Installer,
#  denn die API migriert die Datenbank beim Start (auch die Migrationen der Addons).
#
#    scripts/backup-db.sh <api-container> [sicherungsordner]
#
#  Liest die Verbindung (ConnectionStrings__DefaultConnection) und das Passwort (Secret Db__Password)
#  aus dem LAUFENDEN API-Container und sichert mit pg_dump aus dem passenden postgres-Image über
#  dessen Netzwerk — klappt also für die Datenbank im eigenen Container wie für eine externe.
#  Standardordner: ~/larp-art-backups, die letzten 10 Sicherungen je Container bleiben.
#
#  Endet mit Fehler (Exit 1), wenn die Sicherung nicht vollständig ist. Dann nicht aktualisieren.
#  Dieselbe Datei liegt in larp-art-web und in den Addon-Repos (scripts/backup-db.sh) — Änderungen
#  in alle Kopien übernehmen.
# =================================================================
set -euo pipefail

api="${1:?Nutzung: $0 <api-container> [sicherungsordner]}"
dir="${2:-$HOME/larp-art-backups}"

fail() { echo -e "\033[31m✗ $*\033[0m" >&2; exit 1; }
ok() { echo -e "\033[32m✓ $*\033[0m"; }

[ "$(docker inspect -f '{{.State.Running}}' "$api" 2>/dev/null)" = "true" ] \
    || fail "API-Container $api läuft nicht — ohne ihn kennt dieses Skript die Datenbank nicht."

conn="$(docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' "$api" | sed -n 's/^ConnectionStrings__DefaultConnection=//p' | head -1)"
[ -n "$conn" ] || fail "Im Container $api steht keine Datenbankverbindung (ConnectionStrings__DefaultConnection)."

# Wert aus "Host=...;Port=...;Database=...;Username=...;Password=..." (Groß-/Kleinschreibung egal)
part() { printf '%s' "$conn" | tr ';' '\n' | sed -n "s/^[[:space:]]*$1[[:space:]]*=[[:space:]]*//Ip" | head -1; }
host="$(part Host)"
port="$(part Port)"; port="${port:-5432}"
db="$(part Database)"
user="$(part Username)"; [ -n "$user" ] || user="$(part 'User Id')"
pass="$(part Password)"
[ -n "$pass" ] || pass="$(docker exec "$api" cat /run/secrets/Db__Password 2>/dev/null || true)"
[ -n "$host" ] && [ -n "$db" ] && [ -n "$user" ] && [ -n "$pass" ] \
    || fail "Verbindungsdaten unvollständig (Host, Datenbank, Benutzer oder Passwort fehlt)."

# Passwort nur über die Umgebung an docker übergeben, nie als Argument (wäre in der Prozessliste sichtbar)
export PGPASSWORD="$pass"
pg() { docker run --rm --network "container:$api" -e PGPASSWORD "$@"; }

# pg_dump muss mindestens so neu sein wie der Server
ver="$(pg postgres:16-alpine psql -h "$host" -p "$port" -U "$user" -d "$db" -tAc 'show server_version_num' 2>/dev/null | tr -d '[:space:]')" \
    || fail "Datenbank $db auf $host:$port nicht erreichbar."
[[ "$ver" =~ ^[0-9]+$ ]] || fail "Version der Datenbank nicht lesbar."
image="postgres:$((ver / 10000))-alpine"

umask 077
mkdir -p "$dir"
chmod 700 "$dir"
name="$(docker inspect -f '{{.Name}}' "$api" | tr -d '/')"
file="$dir/${name}-$(date +%Y%m%d_%H%M%S).sql.gz"

echo "→ Sichere Datenbank $db ($host:$port) mit $image ..."
if ! pg "$image" pg_dump -h "$host" -p "$port" -U "$user" -d "$db" | gzip > "$file"; then
    rm -f "$file"
    fail "pg_dump ist fehlgeschlagen — keine Sicherung."
fi
if ! gzip -dc "$file" | grep -q -- '-- PostgreSQL database dump complete'; then
    rm -f "$file"
    fail "Sicherung unvollständig — abgebrochen."
fi
unset PGPASSWORD
ok "Datenbank gesichert: $file ($(du -h "$file" | cut -f1))"

# Ältere Sicherungen desselben Containers aufräumen (die letzten 10 bleiben)
ls -1t "$dir/${name}-"*.sql.gz 2>/dev/null | tail -n +11 | xargs -r rm --
