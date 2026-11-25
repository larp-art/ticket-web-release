#!/bin/bash
# =================================================================
#  Larp-Art-Tickets — Datenbank-Server-Installer
#  Richtet NUR den PostgreSQL-Container ein, für ein Multi-Host-Setup mit
#  Datenbank auf einem eigenen, separaten Server (siehe scripts/install.sh,
#  Komponentenauswahl -> "PostgreSQL-Datenbank hier installieren?" -> nein).
#  Voraussetzung: Git bereits installiert, Repo geklont, in diesem Verzeichnis.
#  Danach erneut ausführbar — vorhandene .env/secrets werden nicht überschrieben.
# =================================================================

set -e
SCRIPT_PATH="$(cd "$(dirname "$0")" && pwd)/$(basename "$0")"
cd "$(dirname "$0")/.."

CYAN='\033[0;36m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
RED='\033[0;31m'
BOLD='\033[1m'
DIM='\033[2m'
NC='\033[0m'

info()    { echo -e "${CYAN}→ $*${NC}"; }
success() { echo -e "${GREEN}✓ $*${NC}"; }
warn()    { echo -e "${YELLOW}⚠ $*${NC}"; }
abort()   { echo -e "${RED}✗ $*${NC}"; exit 1; }
header()  { echo -e "\n${BOLD}$*${NC}"; }
explain() { echo -e "${DIM}$*${NC}"; }

# Prüft, ob TCP-Port $1 auf diesem Host schon belegt ist.
port_in_use() {
    local port="$1"
    if command -v ss &>/dev/null; then
        ss -tln 2>/dev/null | awk '{print $4}' | grep -qE "[.:]${port}\$"
    else
        (exec 3<>"/dev/tcp/127.0.0.1/$port") 2>/dev/null && { exec 3<&- 3>&-; return 0; }
        return 1
    fi
}

if [ "${1:-}" = "--answers" ]; then
    # shellcheck source=scripts/install-answers.sh
    source "$(dirname "$SCRIPT_PATH")/install-answers.sh"
    installdb_from_answers "${2:?Nutzung: $0 --answers <ordner>}"
    exit 0
fi

# Wie in install.sh: erst aktuellen Stand holen, damit hier keine veraltete Version läuft.
if [ -n "${LARP_ART_SKIP_UPDATE:-}" ]; then
    :   # frisch von install.sh geklont
elif ! command -v git &>/dev/null; then
    warn "git nicht gefunden — automatisches Update übersprungen."
elif ! git rev-parse --is-inside-work-tree &>/dev/null; then
    warn "Kein Git-Checkout erkannt — überspringe automatisches Update."
elif [ -n "$(git status --porcelain)" ]; then
    warn "Lokale Änderungen in diesem Checkout gefunden — automatisches Update übersprungen."
else
    BRANCH="$(git branch --show-current)"
    if [ -n "$BRANCH" ]; then
        BEFORE="$(git rev-parse HEAD)"
        if git fetch origin "$BRANCH" && git pull --ff-only origin "$BRANCH"; then
            AFTER="$(git rev-parse HEAD)"
            if [ "$BEFORE" != "$AFTER" ]; then
                echo "✓ Update eingespielt ($(git log -1 --format='%h %s')) — starte neu..."
                exec "$SCRIPT_PATH" "$@"
            fi
        fi
    fi
fi

echo ""
echo "╔══════════════════════════════════════════════════╗"
echo "║  Larp-Art-Tickets — Datenbank-Server-Installer   ║"
echo "╚══════════════════════════════════════════════════╝"
echo ""
echo "Richtet NUR den PostgreSQL-Container ein — für ein Multi-Host-Setup, bei dem die"
echo "Datenbank auf einem eigenen Server läuft, getrennt vom App-Server (API/Frontend)."
echo "Für einen Einzelserver-Aufbau stattdessen scripts/install.sh verwenden."
echo ""
read -rp "Drücke Enter zum Start..."


# ── 1. Docker prüfen ──────────────────────────────────────────────

header "1/4  Docker"

if ! command -v docker &>/dev/null; then
    info "Docker nicht gefunden. Installiere Docker..."
    curl -fsSL https://get.docker.com | sh
    sudo usermod -aG docker "$USER"
    success "Docker installiert."
    warn "Möglicherweise ist ein Logout/Login nötig damit die Gruppe wirkt."
else
    success "Docker $(docker --version | grep -oE '[0-9]+\.[0-9]+\.[0-9]+' | head -1) gefunden."
fi

if ! docker compose version &>/dev/null 2>&1; then
    abort "docker compose (Plugin) nicht gefunden. Docker >= 24 installieren: https://docs.docker.com/engine/install/"
fi
success "Docker Compose $(docker compose version --short) gefunden."


# ── 2. Bind-Adresse & Port ────────────────────────────────────────

header "2/4  Netzwerk"
explain "Postgres muss vom App-Server aus erreichbar sein — dafür NICHT 127.0.0.1 (nur lokal"
explain "erreichbar), sondern die LAN-IP DIESES Servers verwenden. NIEMALS 0.0.0.0 oder eine"
explain "öffentliche IP — Postgres darf nicht aus dem offenen Internet erreichbar sein, nur aus"
explain "dem internen Netz zwischen den beiden Servern (ggf. zusätzlich per Firewall absichern,"
explain "z.B. ufw allow from <App-Server-IP> to any port 5432)."
echo ""

if [ -f .env ]; then
    warn ".env existiert bereits — wird nicht überschrieben."
else
    cp .env.example .env
    success ".env aus Vorlage erstellt."
fi
# shellcheck disable=SC1091
source .env

# "ip route get" fragt den Kernel, welche IP für ausgehenden Verkehr genutzt würde —
# zuverlässiger als "hostname -I | erste IP", die auf Docker-Hosts oft zuerst eine interne
# Bridge-IP (z.B. 172.x aus einem docker-compose-Netzwerk) statt der echten LAN-IP liefert,
# sobald mehrere Compose-Projekte auf demselben Server laufen.
DETECTED_IP="$(ip route get 1.1.1.1 2>/dev/null | awk '{for(i=1;i<=NF;i++) if ($i=="src") print $(i+1)}' | head -1)"
DETECTED_IP="${DETECTED_IP:-$(hostname -I 2>/dev/null | tr ' ' '\n' | grep -vE '^(172\.(1[6-9]|2[0-9]|3[0-1])\.|127\.)' | head -1)}"
read -rp "LAN-IP dieses Servers [${POSTGRES_BIND_ADDR:-${DETECTED_IP:-bitte eingeben}}]: " chosen_addr
chosen_addr="${chosen_addr:-${POSTGRES_BIND_ADDR:-$DETECTED_IP}}"
if [ -z "$chosen_addr" ] || [ "$chosen_addr" = "127.0.0.1" ]; then
    abort "Keine gültige LAN-IP angegeben — 127.0.0.1 wäre vom App-Server aus nicht erreichbar."
fi

while true; do
    read -rp "Port für Postgres [${POSTGRES_BIND_PORT:-5432}]: " chosen_port
    chosen_port="${chosen_port:-${POSTGRES_BIND_PORT:-5432}}"
    if ! [[ "$chosen_port" =~ ^[0-9]+$ ]] || [ "$chosen_port" -lt 1 ] || [ "$chosen_port" -gt 65535 ]; then
        warn "Bitte eine Portnummer zwischen 1 und 65535 eingeben."
        continue
    fi
    if port_in_use "$chosen_port"; then
        warn "Port $chosen_port ist auf diesem Server bereits belegt — bitte einen anderen wählen."
        continue
    fi
    break
done

for pair in "POSTGRES_BIND_ADDR=$chosen_addr" "POSTGRES_BIND_PORT=$chosen_port"; do
    key="${pair%%=*}"
    if grep -aq "^${key}=" .env; then
        sed -i "s#^${key}=.*#${pair}#" .env
    else
        echo "$pair" >> .env
    fi
done
POSTGRES_BIND_ADDR="$chosen_addr"
POSTGRES_BIND_PORT="$chosen_port"
success "Postgres wird auf ${POSTGRES_BIND_ADDR}:${POSTGRES_BIND_PORT} erreichbar sein (in .env gespeichert)."


# ── 3. DB-Passwort ────────────────────────────────────────────────

header "3/4  Datenbank-Passwort"
explain "Nur secrets/Db__Password wird hier gebraucht (nicht die restlichen Secrets aus"
explain "generate-secrets.sh, die sind für den App-Server). Zufällig generiert, damit du es"
explain "am Ende 1:1 auf den App-Server übertragen kannst — dort muss exakt derselbe Wert in"
explain "secrets/Db__Password stehen, sonst kann die API sich nicht verbinden."
echo ""

mkdir -p secrets
chmod 700 secrets

if [ -s secrets/Db__Password ]; then
    warn "secrets/Db__Password existiert bereits und hat einen Wert — wird nicht überschrieben."
    DB_PASSWORD_VALUE="$(cat secrets/Db__Password)"
else
    DB_PASSWORD_VALUE="$(openssl rand -base64 24 | tr -d '/+=')"
    printf '%s' "$DB_PASSWORD_VALUE" > secrets/Db__Password
    chmod 600 secrets/Db__Password
    success "secrets/Db__Password zufällig erzeugt."
fi


# ── 4. Container starten ──────────────────────────────────────────

header "4/4  Container starten"

info "Baue und starte Postgres..."
docker compose --profile db up -d postgres
success "Container gestartet."

info "Warte auf Postgres..."
for _ in $(seq 1 15); do
    if docker compose --profile db exec -T postgres pg_isready -U larp_art &>/dev/null; then
        success "Postgres ist bereit."
        break
    fi
    sleep 2
done


# ── Zusammenfassung ────────────────────────────────────────────────

header "Fertig"

echo ""
echo "╔══════════════════════════════════════════════════════════════╗"
echo "║  Larp-Art-Tickets — Datenbank-Server bereit                    ║"
echo "╚══════════════════════════════════════════════════════════════╝"
echo ""
echo "Auf dem APP-SERVER (wo scripts/install.sh läuft/lief) jetzt Folgendes eintragen:"
echo ""
echo "1. In .env, DATABASE_URL setzen auf:"
echo ""
echo "   DATABASE_URL=Host=${POSTGRES_BIND_ADDR};Port=${POSTGRES_BIND_PORT};Database=larp_art;Username=larp_art"
echo ""
echo "2. In secrets/Db__Password (auf dem App-Server!) exakt diesen Wert eintragen:"
echo ""
echo "   ${DB_PASSWORD_VALUE}"
echo ""
warn "Dieser Wert wird nicht noch einmal angezeigt — jetzt kopieren, z.B.:"
echo ""
echo "   printf '%s' '${DB_PASSWORD_VALUE}' > secrets/Db__Password   # auf dem App-Server ausführen"
echo ""
echo "3. Auf dem App-Server danach: docker compose up -d --build api"
echo ""
echo "Logs hier:  docker compose --profile db logs -f postgres"
echo ""

# Maschinenlesbarer Block für automatisierte Weiterverarbeitung (z.B. install.sh, das dieses
# Skript per SSH auf einem anderen Host anstößt und die Werte hier herausparst) — die
# menschenlesbare Zusammenfassung oben bleibt unabhängig davon bestehen.
echo "===LARP_ART_INSTALLDB_RESULT_START==="
echo "DATABASE_URL=Host=${POSTGRES_BIND_ADDR};Port=${POSTGRES_BIND_PORT};Database=larp_art;Username=larp_art"
echo "DB_PASSWORD=${DB_PASSWORD_VALUE}"
echo "===LARP_ART_INSTALLDB_RESULT_END==="
