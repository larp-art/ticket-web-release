#!/bin/bash
# =================================================================
#  Larp Art — Secrets anlegen
#  Legt die Dateien unter secrets/ an, die docker-compose.yml als
#  Docker-Compose-Secrets in die Container mountet (siehe secrets/README.md).
#  Erneut ausführbar — fragt vor dem Überschreiben vorhandener Dateien nach.
#
#  Für ein bereits laufendes System NICHT dieses Skript verwenden, um Db__Password
#  neu zu generieren — siehe secrets/README.md, Abschnitt "Migration".
# =================================================================

set -e
cd "$(dirname "$0")/.."

CYAN='\033[0;36m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
NC='\033[0m'

info()    { echo -e "${CYAN}→ $*${NC}"; }
success() { echo -e "${GREEN}✓ $*${NC}"; }
warn()    { echo -e "${YELLOW}⚠ $*${NC}"; }

mkdir -p secrets
chmod 700 secrets

# $1 = Dateiname, $2 = Wert, $3 = optionale Extra-Warnung vor der Überschreiben-Frage
write_secret() {
    local file="secrets/$1" value="$2" danger_note="$3"
    if [ -f "$file" ]; then
        [ -n "$danger_note" ] && warn "$danger_note"
        read -rp "  secrets/$1 existiert bereits — überschreiben? [j/N]: " answer
        case "$answer" in [Jj]*) ;; *) info "secrets/$1 unverändert gelassen."; return ;; esac
    fi
    printf '%s' "$value" > "$file"
    chmod 600 "$file"
}

# Docker Compose verlangt, dass jede in docker-compose.yml gelistete Secret-Datei existiert —
# sonst startet der Container gar nicht, selbst für Secrets, die die Anwendung selbst als
# optional behandelt (E-Mail/R2). Leer gelassene Werte werden deshalb IMMER als leere Datei
# angelegt (nicht einfach übersprungen), damit "docker compose up" auch ohne diese Integrationen
# startet — die Anwendung selbst geht mit einem leeren Wert genauso um wie zuvor mit einer
# fehlenden .env-Variable.
# $1 = Dateiname, $2 = Prompt-Text, $3 = optionale Mindestlänge (leer bleibt trotzdem immer
# erlaubt, um den Wert bewusst überspringen zu können — nur ein NICHT-leerer, zu kurzer Wert
# wird abgelehnt).
prompt_secret() {
    local file="secrets/$1" prompt="$2" min_length="${3:-0}" value
    if [ -f "$file" ]; then
        read -rp "  secrets/$1 existiert bereits — überschreiben? [j/N]: " answer
        case "$answer" in [Jj]*) ;; *) info "secrets/$1 unverändert gelassen."; return ;; esac
    fi
    while true; do
        read -rsp "  $prompt: " value
        echo ""
        if [ -n "$value" ] && [ "$min_length" -gt 0 ] && [ "${#value}" -lt "$min_length" ]; then
            warn "Mindestens $min_length Zeichen nötig (aktuell ${#value}) — die Anwendung lehnt"
            warn "kürzere Passwörter beim Seeding sonst kommentarlos ab, ohne einen Admin anzulegen."
            continue
        fi
        break
    done
    printf '%s' "$value" > "$file"
    chmod 600 "$file"
    if [ -z "$value" ]; then
        warn "Leer gelassen — secrets/$1 als leere Datei angelegt, später jederzeit mit diesem Skript nachtragbar."
    fi
}

# Admin-Startpasswort: Pflicht — ohne Admin ist die Instanz nicht bedienbar (die API würde sonst ein
# Zufallspasswort erzeugen, das dann nur im Container-Log steht). Leer gelassen = hier zufällig erzeugen
# und einmal anzeigen. Mind. 10 Zeichen mit einer Ziffer, wie die API es beim Anlegen verlangt.
prompt_admin_password() {
    local file="secrets/Seed__AdminPassword" value answer
    if [ -s "$file" ]; then
        read -rp "  secrets/Seed__AdminPassword existiert bereits — überschreiben? [j/N]: " answer
        case "$answer" in [Jj]*) ;; *) info "secrets/Seed__AdminPassword unverändert gelassen."; return ;; esac
    fi
    while true; do
        read -rsp "  Start-Passwort für den Admin-Account (mind. 10 Zeichen mit Ziffer, leer = zufällig erzeugen): " value
        echo ""
        if [ -z "$value" ]; then
            while true; do
                value="$(LC_ALL=C tr -dc 'A-HJ-NP-Za-km-z2-9' </dev/urandom | head -c 20)"
                [[ "$value" =~ [0-9] && "$value" =~ [A-Z] && "$value" =~ [a-z] ]] && break
            done
            echo ""
            warn "Zufälliges Admin-Startpasswort (jetzt notieren — steht auch in secrets/Seed__AdminPassword):"
            echo ""
            echo "      $value"
            echo ""
            break
        fi
        if [ "${#value}" -lt 10 ] || ! [[ "$value" =~ [0-9] ]]; then
            warn "Mindestens 10 Zeichen und eine Ziffer nötig — sonst lehnt die API das Passwort beim Anlegen ab."
            continue
        fi
        break
    done
    printf '%s' "$value" > "$file"
    chmod 600 "$file"
}

echo ""
echo "╔══════════════════════════════════════╗"
echo "║   Larp Art — Secrets anlegen         ║"
echo "╚══════════════════════════════════════╝"
echo ""

info "Zufällig generiert:"
write_secret "Db__Password" "$(openssl rand -base64 24 | tr -d '/+=')" \
$'ACHTUNG: Läuft die Datenbank schon (z.B. beim erneuten Ausführen dieses Skripts auf einer\nbestehenden Installation) — ein NEUER Wert passt nicht mehr zum Passwort, das Postgres beim\nallerersten Start schon fest gespeichert hat. Die App kann sich dann nicht mehr verbinden, bis\ndie Datenbank neu initialisiert wird (Datenverlust!). Nur überschreiben bei einer noch nie\ngestarteten Datenbank. Siehe secrets/README.md, Abschnitt "Migration".'
success "secrets/Db__Password"
write_secret "Jwt__Secret" "$(openssl rand -base64 48)"
success "secrets/Jwt__Secret"
write_secret "Jwt__OfflineSecret" "$(openssl rand -base64 48)"
success "secrets/Jwt__OfflineSecret"

echo ""
info "Diese Werte kennst nur du — bitte eingeben (Eingabe wird nicht angezeigt):"
prompt_admin_password
prompt_secret "Email__Password" "SMTP-Passwort (EMAIL_USERNAME in .env, leer lassen wenn (noch) kein E-Mail-Versand)"
prompt_secret "Cloudflare__R2AccessKey" "Cloudflare R2 Access Key (leer lassen wenn (noch) keine Bildergalerien/R2)"
prompt_secret "Cloudflare__R2SecretKey" "Cloudflare R2 Secret Key (leer lassen wenn (noch) keine Bildergalerien/R2)"
prompt_secret "Licensing__Key" "Lizenzschlüssel (LART-…, von larp-art.eu; leer lassen = läuft, zeigt aber öffentlich „nicht lizenziert“)"

echo ""
success "Fertig. secrets/ enthält jetzt die verfügbaren Werte (chmod 600)."
warn "Fehlende optionale Werte (E-Mail/R2) später einfach erneut mit diesem Skript nachtragen."
