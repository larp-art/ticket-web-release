#!/bin/bash
# =================================================================
#  Larp-Art-Tickets — CLI-Installer
#  Einmalig auf dem Ubuntu/Debian-Server ausführen.
#  Voraussetzung: Git bereits installiert, Repo geklont, in diesem Verzeichnis.
#  Danach erneut ausführbar — vorhandene .env/secrets werden nicht überschrieben.
# =================================================================

set -e
# Absoluter Pfad zu diesem Skript, VOR dem cd unten ermittelt und für den Selbst-Neustart
# nach einem Update weiter unten verwendet (statt des rohen $0) — bare $0 ohne "/" (z.B. bei
# "bash install.sh" direkt aus scripts/ heraus) würde exec sonst als PATH-Suche statt als
# Dateipfad relativ zum (durch den folgenden cd geänderten) Arbeitsverzeichnis interpretieren.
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

ask_yn() {
    local label="$1" default_answer="$2" answer
    read -rp "$label [${default_answer}]: " answer
    answer=${answer:-$default_answer}
    case "$answer" in
        [Jj]*|[Yy]*) return 0 ;;
        *) return 1 ;;
    esac
}

# Fragt einen einzelnen .env-Wert interaktiv ab (mit Vorschlag aus dem aktuellen Wert in .env)
# und schreibt ihn direkt in die Datei — $1 = Schlüssel, $2 = Anzeigetext, $3 = optionaler
# Vorschlag falls der Schlüssel in .env noch leer/nicht vorhanden ist.
ask_value() {
    local key="$1" label="$2" fallback="$3" current value
    current="$(grep -a "^${key}=" .env 2>/dev/null | cut -d= -f2-)"
    while true; do
        read -rp "$label [${current:-$fallback}]: " value || abort "Keine Eingabe mehr für $key."
        value="${value:-${current:-$fallback}}"
        # Steuerzeichen raus (z.B. Terminal-/Encoding-Artefakte beim Tippen über SSH) — sonst können
        # unsichtbare Bytes in der .env landen, die spätere Zeilen durcheinanderbringen.
        value="$(printf '%s' "$value" | tr -d '\000-\010\013-\037\177')"
        # Gültiges UTF-8? Ein ungültiges Byte (z.B. ein Umlaut aus einem Terminal mit anderer Kodierung) macht die .env
        # für grep "binär" — Werte ließen sich danach nicht mehr lesen und Abfragen liefen endlos.
        printf '%s\n' "$value" | LC_ALL=C.UTF-8 grep -qax '.*' && break
        warn "Die Eingabe enthält ungültige Zeichen (kein UTF-8) — bitte erneut eingeben."
    done
    if grep -aq "^${key}=" .env; then
        # C-Locale: ersetzt die ganze Zeile auch dann, wenn dort noch ein ungültiges Byte steht
        LC_ALL=C sed -i "s#^${key}=.*#${key}=${value}#" .env
    else
        echo "${key}=${value}" >> .env
    fi
}

# Prüft, ob TCP-Port $1 auf diesem Host schon belegt ist (von diesem oder einem anderen
# Dienst/Docker-Stack) — ss zuerst (Standard auf Debian/Ubuntu), sonst ein simpler
# /dev/tcp-Verbindungsversuch als Fallback.
port_in_use() {
    local port="$1"
    if command -v ss &>/dev/null; then
        ss -tln 2>/dev/null | awk '{print $4}' | grep -qE "[.:]${port}\$"
    else
        (exec 3<>"/dev/tcp/127.0.0.1/$port") 2>/dev/null && { exec 3<&- 3>&-; return 0; }
        return 1
    fi
}

# Sucht ab $1 aufwärts den ersten freien Port (max. 50 Versuche) — nur ein Vorschlag für den
# Prompt danach, port_in_use() prüft den tatsächlich gewählten Port ohnehin noch einmal.
find_free_port() {
    local port="$1" tries=0
    while port_in_use "$port" && [ "$tries" -lt 50 ]; do
        port=$((port + 1))
        tries=$((tries + 1))
    done
    echo "$port"
}

if [ "${1:-}" = "--answers" ]; then
    # shellcheck source=scripts/install-answers.sh
    source "$(dirname "$SCRIPT_PATH")/install-answers.sh"
    install_from_answers "${2:?Nutzung: $0 --answers <ordner>}"
    exit 0
fi

# Installationsverzeichnis bestätigen/wählen — bewusst als Erstes, vor dem Auto-Update unten,
# damit das ggf. schon am neuen Ort läuft statt am alten. Läuft das Skript schon im richtigen
# Verzeichnis (Standardfall: Enter drücken), passiert hier nichts weiter.
CURRENT_DIR="$(pwd)"
echo ""
read -rp "Installationsverzeichnis [${CURRENT_DIR}]: " TARGET_DIR
TARGET_DIR="${TARGET_DIR:-$CURRENT_DIR}"
case "$TARGET_DIR" in
    /*) : ;;                              # schon absolut
    *) TARGET_DIR="${CURRENT_DIR}/${TARGET_DIR}" ;;
esac

if [ "$TARGET_DIR" != "$CURRENT_DIR" ]; then
    if [ -f "$TARGET_DIR/scripts/install.sh" ]; then
        info "Existierender Checkout in $TARGET_DIR gefunden — wechsle dorthin."
    else
        info "Klone nach $TARGET_DIR ..."
        REPO_URL="$(git remote get-url origin 2>/dev/null || echo 'https://gitlab.larp-art.eu/larp-art/release/tickets/release.git')"
        mkdir -p "$(dirname "$TARGET_DIR")"
        git clone "$REPO_URL" "$TARGET_DIR"
    fi
    success "Starte den Installer von $TARGET_DIR neu..."
    echo ""
    exec "$TARGET_DIR/scripts/install.sh" "$@"
fi

# Holt vor allem anderen den aktuellen Stand aus GitLab, damit z.B. auf einem Server mit
# älterem Checkout nicht versehentlich eine veraltete Installer-Version läuft. Lokale
# Änderungen werden NIE stillschweigend überschrieben (siehe unten) — passt das nicht, bricht
# dieser Schritt bewusst nur mit einem Hinweis ab, statt irgendwas zu verwerfen.
if ! command -v git &>/dev/null; then
    warn "git nicht gefunden — automatisches Update übersprungen. Ohne git installiert lässt"
    warn "sich dieses Skript später auch nicht per \"git pull\" aktualisieren — nachinstallieren:"
    warn "  sudo apt install git"
elif ! git rev-parse --is-inside-work-tree &>/dev/null; then
    warn "Kein Git-Checkout erkannt — überspringe automatisches Update."
elif [ -n "$(git status --porcelain)" ]; then
    warn "Lokale Änderungen in diesem Checkout gefunden (git status) — automatisches Update"
    warn "übersprungen, damit nichts überschrieben wird. Bei Bedarf erst committen/stashen,"
    warn "dann dieses Skript erneut starten."
else
    BRANCH="$(git branch --show-current)"
    if [ -z "$BRANCH" ]; then
        warn "Kein Branch ausgecheckt (detached HEAD) — überspringe automatisches Update."
    else
        echo "→ Hole aktuellen Stand von origin/$BRANCH..."
        BEFORE="$(git rev-parse HEAD)"
        if git fetch origin "$BRANCH" && git pull --ff-only origin "$BRANCH"; then
            AFTER="$(git rev-parse HEAD)"
            if [ "$BEFORE" != "$AFTER" ]; then
                echo "✓ Update eingespielt ($(git log -1 --format='%h %s')) — starte mit neuem Stand neu..."
                echo ""
                # Nicht einfach weiterlaufen: dieses Skript liegt selbst im gerade aktualisierten
                # Checkout, ein laufender bash-Prozess darf seine eigene Quelldatei nicht unter
                # sich verändert bekommen (führt zu unvorhersagbarem Verhalten, je nachdem wie
                # viel bash schon gepuffert hat). exec startet einen frischen Prozess, der die
                # neue Datei von vorne liest.
                exec "$SCRIPT_PATH" "$@"
            fi
        else
            warn "Automatisches Update fehlgeschlagen (z.B. divergierte Historie) — bitte"
            warn "manuell prüfen (git status / git log) und danach erneut starten."
        fi
    fi
fi

echo ""
echo "╔══════════════════════════════════════════════════╗"
echo "║        Larp-Art-Tickets — CLI-Installer          ║"
echo "╚══════════════════════════════════════════════════╝"
echo ""
echo "Richtet den kompletten Stack auf diesem Server ein: PostgreSQL-Datenbank, das .NET-"
echo "Backend (API), das React-Frontend und optional einen Reverse Proxy für Domain/HTTPS."
echo "Alles läuft als Docker-Container, orchestriert über docker-compose.yml — dieses Skript"
echo "bereitet nur Konfiguration/Secrets vor und startet dann die passenden Container."
echo ""
echo "Ablauf:"
echo "  1. Docker & Docker Compose"
echo "  2. Konfiguration (.env) — Domain, E-Mail-Absender, nicht-geheime Einstellungen"
echo "  3. Secrets — DB-Passwort, JWT-Signierschlüssel, Admin-Passwort, ..."
echo "  4. Komponenten — welche Container sollen HIER laufen (DB/API/Frontend/int. Nginx)"
echo "  5. Domain & HTTPS — Reverse Proxy für eine echte Domain (optional)"
echo "  6. Container bauen & starten"
echo ""

EXISTING_INSTALL=0
if [ -f .env ] || [ -n "$(docker compose ps -aq 2>/dev/null)" ]; then
    EXISTING_INSTALL=1
    warn "Es sieht nach einer bestehenden Installation in diesem Verzeichnis aus (.env und/oder"
    warn "vorhandene Container)."
    if ask_yn "Komplett zurücksetzen (Container, Volumes — Datenbank-Inhalt! —, .env, secrets löschen) und neu aufsetzen?" "N"; then
        info "Setze zurück..."
        # Auch hier vorher sichern: der Inhalt wäre sonst unwiederbringlich weg
        API_ID="$(docker compose ps -q api 2>/dev/null || true)"
        if [ -n "$API_ID" ] && ! "$(dirname "$SCRIPT_PATH")/backup-db.sh" "$API_ID"; then
            ask_yn "Sicherung fehlgeschlagen. Trotzdem alles löschen?" "N" || abort "Abgebrochen, nichts gelöscht."
        fi
        EXISTING_INSTALL=0
        docker compose --profile db down -v 2>/dev/null || true
        rm -f .env
        find secrets -mindepth 1 -not -name '.gitkeep' -not -name 'README.md' -delete 2>/dev/null || true
        success "Zurückgesetzt — Installation startet komplett neu."
    else
        info "Bestehende Werte bleiben erhalten, wo möglich (siehe jeweiliger Schritt)."
    fi
    echo ""
fi

read -rp "Drücke Enter zum Start..."


# ── 1. Docker prüfen / installieren ──────────────────────────────

header "1/6  Docker"
explain "Die gesamte Anwendung läuft in Docker-Containern — Postgres, API und Frontend sind"
explain "jeweils eigene, voneinander isolierte Prozesse, die über ein internes Docker-Netzwerk"
explain "miteinander reden (z.B. spricht die API den Datenbank-Container einfach als Hostname"
explain "\"postgres\" an, kein manuelles Netzwerk-Setup nötig). Docker Compose orchestriert das"
explain "alles anhand von docker-compose.yml."
echo ""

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


# ── 2. .env erstellen ─────────────────────────────────────────────

header "2/6  Konfiguration (.env)"
explain "Die .env enthält alle NICHT-geheimen Einstellungen: unter welcher Domain die Seite"
explain "erreichbar ist, wer als Admin-Account per E-Mail-Adresse geseedet werden soll, SMTP-"
explain "Serverdaten (aber nicht das Passwort dazu — das kommt gleich in Schritt 3). Diese Werte"
explain "sind nicht sicherheitskritisch und dürfen z.B. in einem Backup landen."
echo ""

if [ -f .env ]; then
    warn ".env existiert bereits — Werte unten sind mit den aktuell gespeicherten vorbelegt."
else
    cp .env.example .env
    success ".env aus Vorlage erstellt."
fi
echo ""

ask_value "SITE_URL" "Öffentliche URL der Website (kein Slash am Ende)" "https://deine-domain.de"
while true; do
    ask_value "SEED_ADMIN_EMAIL" "E-Mail des ersten Admin-Accounts (Login nach der Installation)" "admin@deine-domain.de"
    SEED_CHECK="$(grep -a '^SEED_ADMIN_EMAIL=' .env | cut -d= -f2-)"
    if [[ "$SEED_CHECK" == *@*.* && "$SEED_CHECK" != "admin@deine-domain.de" ]]; then break; fi
    warn "Bitte eine echte E-Mail-Adresse angeben — damit meldet sich der erste Admin an."
done
ask_value "EMAIL_HOST" "SMTP-Host (nur Passwort dazu kommt in Schritt 3)" "smtp.strato.de"
ask_value "EMAIL_PORT" "SMTP-Port" "465"
ask_value "EMAIL_USERNAME" "SMTP-Benutzername" "noreply@deine-domain.de"
ask_value "EMAIL_FROM" "Absenderadresse für System-E-Mails" "noreply@deine-domain.de"
echo ""
explain "Favicon (optional): URL oder Pfad zu einer Icon-Datei, leer lassen = kein Favicon."
explain "Später jederzeit unter Admin → Einstellungen → Logo & Favicon änderbar."
ask_value "FAVICON_URL" "Favicon-URL" ""

# shellcheck disable=SC1091
source .env

echo ""
success ".env gespeichert."
info "Externe Datenbank statt eines lokalen Postgres-Containers? DATABASE_URL in .env von Hand"
info "anpassen (Option B dort auskommentiert) — Standard passt zum lokalen Container aus Schritt 4."


# ── 3. Secrets erzeugen ───────────────────────────────────────────

header "3/6  Secrets"
explain "Passwörter und API-Keys stehen bewusst NICHT in der .env, sondern als einzelne Dateien"
explain "unter secrets/ (Docker-Compose-Secrets). Grund: .env-Werte landen 1:1 in der Prozess-"
explain "umgebung jedes Containers — sichtbar für jeden mit Zugriff auf \"docker inspect\" oder"
explain "/proc/<pid>/environ. Dateibasierte Secrets sieht dagegen nur der Prozess, der die Datei"
explain "tatsächlich öffnet. Details: secrets/README.md."
echo ""
explain "Konkret werden gleich erzeugt/abgefragt:"
explain "  • DB-Passwort       — für den internen Postgres-Container, zufällig generiert"
explain "  • JWT-Signierschlüssel — damit signiert/prüft die API Login-Tokens; ohne einen"
explain "    ausreichend langen, zufälligen Schlüssel könnten Tokens gefälscht werden, daher"
explain "    weigert sich die API beim Start, wenn er fehlt oder zu kurz ist"
explain "  • Offline-Check-In-Schlüssel — separater Signierschlüssel für die Offline-Check-In-App"
explain "    (siehe docs/offline-checkin.md), unabhängig vom regulären Login-Token"
explain "  • Admin-Startpasswort — Pflicht, für den Account, der beim allerersten Start automatisch"
explain "    angelegt wird (E-Mail dafür steht schon in der .env, SEED_ADMIN_EMAIL). Leer lassen ="
explain "    zufällig erzeugen; beim ersten Login muss ohnehin ein eigenes Passwort gesetzt werden"
explain "  • SMTP-Passwort, Cloudflare-R2-Keys — externe Zugangsdaten, optional (leer lassen"
explain "    geht, dann funktionieren nur E-Mail-Versand bzw. Bildergalerien noch nicht)"
echo ""

./scripts/generate-secrets.sh


# ── 4. Komponentenauswahl ────────────────────────────────────────

header "4/6  Komponenten"
explain "Im Einzelserver-Standardfall laufen alle Bausteine auf diesem einen Server — bei"
explain "einem Multi-Host-Setup (z.B. eigener Datenbankserver) hier nur auswählen, was WIRKLICH"
explain "auf DIESEM Server laufen soll."
echo ""

SERVICES=()
WITH_NGINX=0

explain "PostgreSQL: die Datenbank, in der alle Inhalte/Nutzer/Einstellungen liegen."
if ask_yn "PostgreSQL-Datenbank hier installieren?" "J"; then
    SERVICES+=("postgres")
    COMPOSE_PROFILE="--profile db"
    # Der Host-Port des Postgres-Containers (nur 127.0.0.1) muss auf diesem Server frei sein — bei
    # einer zweiten Instanz auf demselben Server ist 5432 meist schon belegt, und der Start scheitert
    # sonst erst ganz am Ende. Nur bei Neuinstallationen: eine bestehende belegt ihren Port selbst.
    if [ "$EXISTING_INSTALL" = "0" ]; then
        pg_port="$(grep -a '^POSTGRES_BIND_PORT=' .env | cut -d= -f2)"
        pg_port="${pg_port:-5432}"
        if port_in_use "$pg_port"; then
            free_pg_port="$(find_free_port "$pg_port")"
            if grep -aq "^POSTGRES_BIND_PORT=" .env; then
                sed -i "s/^POSTGRES_BIND_PORT=.*/POSTGRES_BIND_PORT=$free_pg_port/" .env
            else
                echo "POSTGRES_BIND_PORT=$free_pg_port" >> .env
            fi
            info "Port $pg_port ist auf diesem Server belegt — Postgres bekommt Port $free_pg_port (POSTGRES_BIND_PORT in .env)."
        fi
    fi
else
    COMPOSE_PROFILE=""
    DB_CONFIGURED=0
    echo ""
    explain "Die Datenbank läuft dann auf einem ANDEREN Server."
    echo ""

    if command -v ssh &>/dev/null && ask_yn "Jetzt per SSH mit dem Datenbank-Server verbinden und installdb.sh dort automatisch ausführen?" "J"; then
        read -rp "SSH-Ziel des Datenbank-Servers (z.B. nutzer@192.168.1.20): " db_ssh_target
        if [ -z "$db_ssh_target" ]; then
            warn "Kein SSH-Ziel angegeben — übersprungen."
        else
            REPO_URL="$(git remote get-url origin 2>/dev/null || echo 'https://gitlab.larp-art.eu/larp-art/release/tickets/release.git')"
            SSH_LOG="$(mktemp)"
            # Zielordner auf dem DB-Server vom eigenen Verzeichnisnamen abgeleitet (nicht fest
            # "larp-art-tickets-db") — sonst würde eine zweite App-Instanz, die denselben
            # DB-Server per SSH-Automatik einrichtet, denselben Checkout/Container einer
            # bereits laufenden anderen Instanz mitbenutzen statt einen eigenen anzulegen
            # (siehe larp-art-base, Vorfall 2026-09-19, dort zuerst gefunden/gefixt).
            REMOTE_DB_DIR="$(basename "$(pwd)")-db"
            info "Zielordner auf dem DB-Server: ~/${REMOTE_DB_DIR} (vom eigenen Verzeichnisnamen abgeleitet)."
            info "Verbinde mit $db_ssh_target — installdb.sh läuft dort interaktiv, bitte dessen Fragen"
            info "direkt hier im Terminal beantworten:"
            echo ""
            set +e
            ssh -t "$db_ssh_target" "set -e
                if [ -d '$REMOTE_DB_DIR/.git' ]; then git -C '$REMOTE_DB_DIR' pull --ff-only 2>/dev/null || true; else git clone '$REPO_URL' '$REMOTE_DB_DIR'; fi
                cd '$REMOTE_DB_DIR'
                chmod +x scripts/installdb.sh
                LARP_ART_SKIP_UPDATE=1 ./scripts/installdb.sh" | tee "$SSH_LOG"
            SSH_EXIT=${PIPESTATUS[0]}
            set -e
            echo ""

            # ssh -t liefert Zeilen mit CR (\\r): das hinge sonst an URL und Passwort
            REMOTE_DB_URL="$(sed -n '/===LARP_ART_INSTALLDB_RESULT_START===/,/===LARP_ART_INSTALLDB_RESULT_END===/p' "$SSH_LOG" | tr -d '\r' | grep -a '^DATABASE_URL=' | cut -d= -f2-)"
            REMOTE_DB_PASSWORD="$(sed -n '/===LARP_ART_INSTALLDB_RESULT_START===/,/===LARP_ART_INSTALLDB_RESULT_END===/p' "$SSH_LOG" | tr -d '\r' | grep -a '^DB_PASSWORD=' | cut -d= -f2-)"
            rm -f "$SSH_LOG"

            if [ "$SSH_EXIT" -eq 0 ] && [ -n "$REMOTE_DB_URL" ] && [ -n "$REMOTE_DB_PASSWORD" ]; then
                if grep -aq "^DATABASE_URL=" .env; then
                    sed -i "s#^DATABASE_URL=.*#DATABASE_URL=${REMOTE_DB_URL}#" .env
                else
                    echo "DATABASE_URL=${REMOTE_DB_URL}" >> .env
                fi
                mkdir -p secrets && chmod 700 secrets
                printf '%s' "$REMOTE_DB_PASSWORD" > secrets/Db__Password
                chmod 600 secrets/Db__Password
                success "DATABASE_URL und secrets/Db__Password automatisch übernommen: ${REMOTE_DB_URL}"
                DB_CONFIGURED=1
            else
                warn "Konnte die Werte nicht automatisch übernehmen (SSH-Fehler oder installdb.sh"
                warn "wurde dort abgebrochen) — bitte unten manuell eintragen."
            fi
        fi
    fi

    if [ "$DB_CONFIGURED" != "1" ]; then
        MANUAL_DB_DIR="$(basename "$(pwd)")-db"
        echo ""
        explain "Manuell: in einer ZWEITEN Konsolen-Sitzung auf dem Datenbank-Server ausführen —"
        explain "eigener Ordnername pro Instanz (hier vorgeschlagen: ${MANUAL_DB_DIR}), NIE einen"
        explain "auf dem DB-Server schon von einer anderen Instanz benutzten Ordner wiederverwenden"
        explain "(sonst läuft die Migration versehentlich gegen deren bestehende Datenbank)."
        echo ""
        echo "    git clone https://gitlab.larp-art.eu/larp-art/release/tickets/release.git ${MANUAL_DB_DIR} && cd ${MANUAL_DB_DIR}"
        echo "    chmod +x scripts/installdb.sh && ./scripts/installdb.sh"
        echo ""
        info "Zeigt am Ende genau die Werte, die hier gebraucht werden (DATABASE_URL + Db__Password)"
        info "— sobald die da sind, hier eintragen (oder mit leerer Eingabe überspringen und später"
        info "manuell in .env / secrets/Db__Password nachtragen):"
        echo ""
        read -rp "LAN-IP/Hostname des Datenbank-Servers [leer = überspringen]: " db_host
        if [ -n "$db_host" ]; then
            read -rp "Port [5432]: " db_port
            db_port="${db_port:-5432}"
            NEW_DB_URL="Host=${db_host};Port=${db_port};Database=larp_art;Username=larp_art"
            if grep -aq "^DATABASE_URL=" .env; then
                sed -i "s#^DATABASE_URL=.*#DATABASE_URL=${NEW_DB_URL}#" .env
            else
                echo "DATABASE_URL=${NEW_DB_URL}" >> .env
            fi
            success "DATABASE_URL in .env gespeichert: ${NEW_DB_URL}"

            warn "secrets/Db__Password muss hier EXAKT denselben Wert haben wie installdb.sh dort"
            warn "am Ende angezeigt hat — jetzt eintragen (Eingabe wird nicht angezeigt):"
            read -rsp "  Db__Password: " db_password
            echo ""
            if [ -n "$db_password" ]; then
                db_password="$(printf '%s' "$db_password" | tr -d '\000-\010\013\014\016-\037\177')"
                mkdir -p secrets && chmod 700 secrets
                printf '%s' "$db_password" > secrets/Db__Password
                chmod 600 secrets/Db__Password
                success "secrets/Db__Password gespeichert."
            else
                warn "Übersprungen — später manuell: printf '%s' '<passwort>' > secrets/Db__Password"
            fi
        else
            warn "Übersprungen — DATABASE_URL und secrets/Db__Password später manuell eintragen"
            warn "(siehe scripts/installdb.sh-Ausgabe auf dem Datenbank-Server)."
        fi
    fi
fi
echo ""

explain "API: das .NET-Backend — Login, alle Datenbankzugriffe, Datei-Uploads, Migrationen"
explain "(läuft beim Start automatisch, keine manuellen Migrationsschritte nötig)."
if ask_yn "API (Backend) hier installieren?" "J"; then
    SERVICES+=("api")
fi
echo ""

explain "Frontend: die React-Oberfläche, die im Browser läuft — redet ausschließlich mit der"
explain "API, hat selbst keine eigene Datenbankanbindung."
if ask_yn "Frontend hier installieren?" "J"; then
    SERVICES+=("frontend")
fi
echo ""

explain "Interner Docker-Nginx: EIN Einstiegspunkt für Browser-Anfragen, der intern zwischen"
explain "API und Frontend aufteilt (z.B. /api/* -> API-Container, alles andere -> Frontend-"
explain "Container) und auf NGINX_BIND_PORT aus der .env lauscht (Standard 8090). Muss auf"
explain "demselben Server wie API/Frontend laufen (nutzt Docker-internes DNS, kein Multi-Host-"
explain "Proxy). Das ist NICHT dasselbe wie der optionale Host-Nginx für eine echte Domain +"
explain "HTTPS gleich in Schritt 5 — dieser hier ist rein intern und spricht nur HTTP."
if ask_yn "Internen Nginx (Reverse Proxy für API+Frontend) hier installieren?" "J"; then
    SERVICES+=("nginx")
    WITH_NGINX=1

    echo ""
    explain "Der Port dafür (NGINX_BIND_PORT) muss auf DIESEM Server eindeutig sein — läuft hier"
    explain "schon ein anderer larp-art-Stack oder sonst ein Dienst auf demselben Port, würde"
    explain "dieser Container gar nicht erst starten. Vorschlag unten ist bereits der erste freie"
    explain "Port ab ${NGINX_BIND_PORT:-8090} (einfach Enter drücken, oder eigenen Port eingeben)."
    SUGGESTED_PORT="$(find_free_port "${NGINX_BIND_PORT:-8090}")"
    while true; do
        read -rp "Port für den internen Nginx [${SUGGESTED_PORT}]: " chosen_port
        chosen_port="${chosen_port:-$SUGGESTED_PORT}"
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
    if grep -aq "^NGINX_BIND_PORT=" .env; then
        sed -i "s/^NGINX_BIND_PORT=.*/NGINX_BIND_PORT=$chosen_port/" .env
    else
        echo "NGINX_BIND_PORT=$chosen_port" >> .env
    fi
    NGINX_BIND_PORT="$chosen_port"
    success "Port $chosen_port ist frei, in .env gespeichert (NGINX_BIND_PORT)."
fi

if [ ${#SERVICES[@]} -eq 0 ]; then
    abort "Keine Komponente ausgewählt — nichts zu tun."
fi


# ── 5. Domain & HTTPS ─────────────────────────────────────────────

header "5/6  Domain & HTTPS"

# Aus SITE_URL (Schritt 2) abgeleitet — dort steckt die Domain schon drin, nicht nochmal
# unabhängig danach fragen.
SITE_DOMAIN="$(echo "${SITE_URL:-}" | sed -E 's#^https?://##; s#/$##')"

if [ "$WITH_NGINX" != "1" ]; then
    info "Kein interner Nginx auf diesem Server (Schritt 4) — Domain/HTTPS-Einrichtung entfällt,"
    info "übersprungen."
else
    explain "So hängen die beiden Nginx-Ebenen zusammen:"
    explain ""
    explain "  Browser --HTTPS--> Host-Nginx (dieser Schritt, System-Paket, TLS-Zertifikat)"
    explain "                        --HTTP, Port ${NGINX_BIND_PORT:-8090}--> interner Docker-Nginx (Schritt 4)"
    explain "                                                        --> API- / Frontend-Container"
    explain ""
    explain "Der Host-Nginx terminiert also TLS (das \"https://\" mit gültigem Zertifikat) und"
    explain "reicht die entschlüsselte Anfrage an den internen Docker-Nginx weiter, der sie dann"
    explain "zwischen API und Frontend aufteilt. Sinnvoll, wenn diese Domain direkt auf diesem"
    explain "Server enden soll. Läuft stattdessen bereits ein zentraler Reverse Proxy auf einem"
    explain "ANDEREN Host im LAN, diesen Schritt überspringen und"
    explain "stattdessen NGINX_BIND_ADDR in .env auf die LAN-IP DIESES Servers setzen."
    echo ""

    if ask_yn "Host-Nginx + Let's-Encrypt-Zertifikat jetzt auf DIESEM Server einrichten?" "N"; then
        read -rp "Domain (ohne https://) [${SITE_DOMAIN:-z.B. tickets.deine-domain.de}]: " DOMAIN
        DOMAIN="${DOMAIN:-$SITE_DOMAIN}"
        if [ -z "$DOMAIN" ]; then
            warn "Keine Domain eingegeben — Schritt übersprungen, später manuell nachholbar."
        else
            info "Erzeuge nginx/vhost.conf aus dem Template (Domain + Port eingesetzt)..."
            # sed statt envsubst — kein Zusatzpaket auf dem Host nötig, und bei nur zwei
            # Platzhaltern reicht das ohne Risiko, versehentlich nginx-eigene $-Variablen
            # (z.B. $host, $remote_addr) im Template mit zu ersetzen.
            sed -e "s/\${DOMAIN}/$DOMAIN/g" -e "s/\${NGINX_BIND_PORT}/${NGINX_BIND_PORT:-8090}/g" \
                nginx/vhost.conf.template > nginx/vhost.conf
            success "nginx/vhost.conf erzeugt (proxy_pass zeigt jetzt auf Port ${NGINX_BIND_PORT:-8090})."
            echo ""
            info "Diesen Server-Teil führt der Installer NICHT automatisch aus — das installiert"
            info "System-Pakete und beantragt ein echtes Zertifikat bei Let's Encrypt, das sollte"
            info "bewusst ein manueller, sichtbarer Schritt bleiben:"
            echo ""
            echo "    sudo apt install nginx certbot python3-certbot-nginx"
            echo "    sudo cp nginx/vhost.conf /etc/nginx/sites-available/larp-art"
            echo "    sudo ln -s /etc/nginx/sites-available/larp-art /etc/nginx/sites-enabled/"
            echo "    sudo nginx -t && sudo systemctl reload nginx"
            echo "    sudo certbot --nginx -d $DOMAIN"
            echo ""
            warn "Wichtig: DNS-A-Record für $DOMAIN muss schon auf diesen Server zeigen, sonst"
            warn "schlägt die Certbot-Domainvalidierung fehl."
            echo ""
            read -rp "Drücke Enter, sobald das erledigt ist (oder einfach weiter, falls du es später nachholst)..." _
        fi
    elif ask_yn "Läuft bereits ein zentraler Reverse Proxy auf einem ANDEREN Host im LAN?" "N"; then
        # "ip route get" fragt den Kernel, welche IP für ausgehenden Verkehr genutzt würde —
        # zuverlässiger als "hostname -I | erste IP", die auf Docker-Hosts oft zuerst eine
        # interne Bridge-IP (z.B. 172.x aus einem docker-compose-Netzwerk) statt der echten
        # LAN-IP liefert, sobald mehrere Compose-Projekte auf demselben Server laufen.
        DETECTED_IP="$(ip route get 1.1.1.1 2>/dev/null | awk '{for(i=1;i<=NF;i++) if ($i=="src") print $(i+1)}' | head -1)"
        DETECTED_IP="${DETECTED_IP:-$(hostname -I 2>/dev/null | tr ' ' '\n' | grep -vE '^(172\.(1[6-9]|2[0-9]|3[0-1])\.|127\.)' | head -1)}"
        read -rp "LAN-IP DIESES Servers (für den Reverse Proxy) [${DETECTED_IP:-bitte eingeben}]: " chosen_addr
        chosen_addr="${chosen_addr:-$DETECTED_IP}"
        if [ -z "$chosen_addr" ] || [ "$chosen_addr" = "127.0.0.1" ]; then
            warn "Keine gültige LAN-IP angegeben — NGINX_BIND_ADDR bleibt 127.0.0.1, damit wäre der"
            warn "Container von einem anderen Host aus nicht erreichbar. Später von Hand in .env"
            warn "nachtragen (NGINX_BIND_ADDR) und danach neu starten: docker compose up -d nginx"
        else
            if grep -aq "^NGINX_BIND_ADDR=" .env; then
                sed -i "s/^NGINX_BIND_ADDR=.*/NGINX_BIND_ADDR=$chosen_addr/" .env
            else
                echo "NGINX_BIND_ADDR=$chosen_addr" >> .env
            fi
            NGINX_BIND_ADDR="$chosen_addr"
            success "NGINX_BIND_ADDR=$chosen_addr in .env gespeichert."
            echo ""
            explain "Das TLS-Zertifikat (https://) kommt auf den Proxy-Host, NICHT hierhin — dieser"
            explain "Server liefert nach außen nur unverschlüsseltes HTTP auf ${chosen_addr}:${NGINX_BIND_PORT:-8090},"
            explain "der Proxy terminiert TLS und leitet intern weiter (genau wie beim Host-Nginx"
            explain "oben, nur eben auf einem anderen Host)."
            echo ""
            read -rp "Domain für diese Instanz (ohne https://) [${SITE_DOMAIN:-leer lassen = ohne Domain}]: " PROXY_DOMAIN
            PROXY_DOMAIN="${PROXY_DOMAIN:-$SITE_DOMAIN}"
            echo ""
            warn "Auf dem Reverse-Proxy-Host jetzt einrichten — Ziel (Upstream):"
            echo ""
            echo "    ${chosen_addr}:${NGINX_BIND_PORT:-8090}"
            echo ""
            TEMPLATE_DOMAIN="${PROXY_DOMAIN:-<deine-domain.de>}"
            info "Schritt-für-Schritt auf dem PROXY-HOST (nicht hier!) auszuführen:"
            echo ""
            echo "  1. Falls dort noch kein Nginx läuft:"
            echo "       sudo apt install nginx certbot python3-certbot-nginx"
            echo ""
            echo "  2. Vhost-Config anlegen, z.B. /etc/nginx/sites-available/${TEMPLATE_DOMAIN}:"
            explain "     (bewusst nur Port 80/HTTP — certbot in Schritt 4 braucht genau so einen"
            explain "     Block für die Domain-Validierung und ergänzt danach SELBST den HTTPS-Teil,"
            explain "     siehe Hinweis unten. Hier noch keine SSL-Direktiven von Hand eintragen.)"
            echo ""
            echo "       server {"
            echo "           listen 80;"
            echo "           server_name ${TEMPLATE_DOMAIN};"
            echo "           client_max_body_size 50M;   # wie interner Nginx — sonst 1M-Default, Uploads scheitern mit 413"
            echo "           location / {"
            echo "               proxy_pass http://${chosen_addr}:${NGINX_BIND_PORT:-8090};"
            echo "               proxy_set_header Host \$host;"
            echo "               proxy_set_header X-Real-IP \$remote_addr;"
            echo "               proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;"
            echo "               proxy_set_header X-Forwarded-Proto \$scheme;"
            echo "           }"
            echo "       }"
            echo ""
            echo "  3. Aktivieren und laden:"
            echo ""
            echo "       sudo ln -s /etc/nginx/sites-available/${TEMPLATE_DOMAIN} /etc/nginx/sites-enabled/"
            echo "       sudo nginx -t && sudo systemctl reload nginx"
            echo ""
            echo "  4. TLS-Zertifikat holen:"
            echo ""
            echo "       sudo certbot --nginx -d ${TEMPLATE_DOMAIN}"
            echo ""
            explain "     Certbot ändert die Datei aus Schritt 2 jetzt selbst: fügt \"listen 443 ssl\""
            explain "     + die Zertifikatspfade zum bestehenden Block hinzu und legt einen zweiten"
            explain "     Block an, der Port 80 automatisch auf https:// umleitet (301 Redirect)."
            explain "     Von Hand ist dafür nichts weiter zu tun."
            echo ""
            if [ -z "$PROXY_DOMAIN" ]; then
                warn "Keine Domain eingegeben — oben \"${TEMPLATE_DOMAIN}\" durch die echte Domain ersetzen."
            else
                warn "DNS-A-Record für ${PROXY_DOMAIN} muss schon auf den PROXY-Host zeigen (nicht auf"
                warn "diesen Server hier), sonst schlägt certbot fehl."
            fi
            info "Anderer Proxy als Nginx (Traefik/HAProxy/Caddy/...): eigene Config-Syntax, Prinzip"
            info "bleibt gleich — TLS terminieren, dann HTTP an ${chosen_addr}:${NGINX_BIND_PORT:-8090} weiterleiten."
            echo ""
            info "Falls hier schon Container aus einem früheren Lauf laufen: die haben noch die alte"
            info "Bind-Adresse (127.0.0.1) — nach Schritt 6 einmal neu starten, damit die neue"
            info "Adresse greift: docker compose up -d nginx"
            echo ""
            read -rp "Drücke Enter, sobald der Reverse Proxy eingerichtet ist (oder einfach weiter, falls du das später nachholst)..." _
        fi
    else
        info "Übersprungen — Anwendung bleibt intern unter http://127.0.0.1:${NGINX_BIND_PORT:-8090} erreichbar."
        info "Später jederzeit nachholbar: dieses Skript erneut ausführen."
    fi
fi


# ── 6. Container bauen und starten ───────────────────────────────

header "6/6  Container starten"
explain "Jetzt werden die ausgewählten Container gebaut (dotnet publish / npm run build laufen"
explain "dabei INNERHALB des jeweiligen Docker-Builds, nichts davon muss auf dem Host installiert"
explain "sein) und gestartet. Die API führt beim ersten Start automatisch alle Datenbank-"
explain "Migrationen aus und legt den Admin-Account aus SEED_ADMIN_EMAIL / secrets/Seed__AdminPassword an"
explain "(nur solange es noch keinen Admin gibt)."

# Vorher selbst anlegen: als Bind-Mount-Ziel von Docker angelegt gehört der Ordner root, und die
# Addon-Installer könnten nicht hineinschreiben.
mkdir -p plugins

# Bestehende Installation: erst die Datenbank sichern, denn die neu gestartete API migriert sie sofort
if [ "$EXISTING_INSTALL" = "1" ]; then
    API_ID="$(docker compose ps -q api 2>/dev/null || true)"
    if [ -n "$API_ID" ]; then
        info "Sichere die Datenbank vor dem Update (nach ~/larp-art-backups)..."
        if ! "$(dirname "$SCRIPT_PATH")/backup-db.sh" "$API_ID"; then
            ask_yn "Sicherung fehlgeschlagen. Trotzdem aktualisieren (Migrationen laufen ohne Sicherung)?" "N" \
                || abort "Abgebrochen — nichts verändert. Fehler oben prüfen oder von Hand sichern."
        fi
    else
        warn "Die API läuft gerade nicht — die Datenbank lässt sich hier nicht automatisch sichern."
        ask_yn "Ohne Sicherung weitermachen (vorher von Hand sichern!)?" "N" || abort "Abgebrochen — nichts verändert."
    fi
fi

info "Baue und starte: ${SERVICES[*]} (kann einige Minuten dauern beim ersten Mal)..."
# shellcheck disable=SC2086
docker compose $COMPOSE_PROFILE up -d --build "${SERVICES[@]}"
success "Container gestartet."

if [ "$WITH_NGINX" = "1" ]; then
    info "Warte kurz auf API-Start..."
    sleep 8

    if curl -sf "http://127.0.0.1:${NGINX_BIND_PORT:-8090}" &>/dev/null; then
        success "Anwendung erreichbar unter http://127.0.0.1:${NGINX_BIND_PORT:-8090}"
    else
        warn "Noch nicht erreichbar — API startet möglicherweise noch."
        warn "Prüfe mit: docker compose logs api"
    fi
else
    info "Kein Nginx auf diesem Server — Health-Check übersprungen."
fi


# ── Zusammenfassung ────────────────────────────────────────────────

header "Fertig"

echo ""
echo "╔══════════════════════════════════════════════════════════════╗"
echo "║  Larp-Art-Tickets — gestartete Komponenten: ${SERVICES[*]}"
echo "╚══════════════════════════════════════════════════════════════╝"
echo ""
echo "Logs:      docker compose logs -f"
echo ""

if [ "$WITH_NGINX" = "1" ]; then
    if [ -n "${NGINX_BIND_ADDR:-}" ] && [ "$NGINX_BIND_ADDR" != "127.0.0.1" ]; then
        echo "Erreichbar (intern, ohne TLS): http://${NGINX_BIND_ADDR}:${NGINX_BIND_PORT:-8090}"
        echo ""
        echo "Nicht vergessen — auf dem Reverse-Proxy-Host als Ziel eintragen:"
        echo "    ${NGINX_BIND_ADDR}:${NGINX_BIND_PORT:-8090}"
        [ -n "${PROXY_DOMAIN:-}" ] && echo "    (Domain: ${PROXY_DOMAIN}, TLS-Zertifikat gehört auf den Proxy-Host, nicht hierhin)"
    else
        echo "Intern erreichbar: http://127.0.0.1:${NGINX_BIND_PORT:-8090}"
    fi
fi

if [ -n "${SEED_ADMIN_EMAIL:-}" ]; then
    echo ""
    echo "Admin-Login: ${SEED_ADMIN_EMAIL} / das Passwort aus secrets/Seed__AdminPassword"
    echo "(nicht hier ausgegeben — Datei enthält es im Klartext für dich zum Nachschlagen)."
    echo "Beim ersten Login muss ein eigenes Passwort gesetzt werden; danach secrets/Seed__AdminPassword"
    echo "am besten leeren (wird nach dem ersten Start nicht mehr gebraucht)."
fi

echo ""
echo "  → Vollständige Anleitung: README.md, Abschnitt Deployment"
echo "  → Secrets später ändern/nachtragen: ./scripts/generate-secrets.sh"
echo "  → Dieses Skript ist erneut ausführbar (z.B. um Domain/HTTPS nachzuholen)."
echo ""
