#!/bin/bash
# =================================================================
#  Installation ohne Rückfragen (install.sh/installdb.sh --answers <ordner>)
#  Für den Installations-Assistenten in Doms kleiner Farm, die den Ordner per SFTP anlegt:
#    <ordner>/env                KEY=VALUE je Zeile, wird in die .env übernommen
#    <ordner>/secrets/<Name>     Inhalt von secrets/<Name>
#  Bricht ab, wenn hier schon eine Installation liegt: bestehende Instanzen fasst dieser Weg nie an.
#  Gibt keine Geheimnisse aus, die Ausgabe landet im Log der Farm.
# =================================================================

# Über ENVIRON statt sed/awk -v: Werte dürfen #, &, / und Backslashes enthalten.
set_env_value() {
    KEY="$1" VALUE="$2" awk '
        BEGIN { prefix = ENVIRON["KEY"] "=" }
        index($0, prefix) == 1 { print prefix ENVIRON["VALUE"]; found = 1; next }
        { print }
        END { if (!found) print prefix ENVIRON["VALUE"] }
    ' .env > .env.tmp
    mv .env.tmp .env
}

apply_answers_env() {
    local answers="$1" line
    [ -f "$answers/env" ] || abort "Antwortdatei $answers/env fehlt."
    [ ! -e .env ] || abort ".env existiert bereits — hier liegt schon eine Installation, nichts verändert."
    cp .env.example .env
    while IFS= read -r line || [ -n "$line" ]; do
        if [ -n "$line" ]; then
            set_env_value "${line%%=*}" "${line#*=}"
        fi
    done < "$answers/env"
    success ".env geschrieben."
}

# $1 = Antwortordner, $2 = Secret-Name. Ohne Antwort: Signierschlüssel zufällig, sonst leere Datei
# (wie "leer lassen" in generate-secrets.sh, z.B. wenn es noch keinen E-Mail-Versand gibt).
write_answer_secret() {
    local answers="$1" name="$2" target="secrets/$2"
    if [ -f "$answers/secrets/$name" ]; then
        cp "$answers/secrets/$name" "$target"
    else
        case "$name" in
            Jwt__*) printf '%s' "$(openssl rand -base64 48)" > "$target" ;;
            *) : > "$target" ;;
        esac
    fi
    chmod 600 "$target"
}

# Aus docker-compose.yml statt fester Liste, denn die Produkte unterscheiden sich (z.B. Licensing__Key).
compose_secret_names() {
    grep -oE 'file: +\./secrets/[A-Za-z0-9_]+' docker-compose.yml | sed 's#.*/##'
}

install_from_answers() {
    local answers="$1" name
    apply_answers_env "$answers"
    mkdir -p secrets
    chmod 700 secrets
    for name in $(compose_secret_names); do
        write_answer_secret "$answers" "$name"
    done
    [ -s secrets/Db__Password ] || abort "secrets/Db__Password fehlt in den Antworten."
    [ -s secrets/Seed__AdminPassword ] || abort "secrets/Seed__AdminPassword fehlt in den Antworten."
    success "secrets/ geschrieben."

    # Vorher selbst anlegen: als Bind-Mount-Ziel von Docker angelegt gehört der Ordner root.
    mkdir -p plugins
    info "Baue und starte api, frontend, nginx (kann einige Minuten dauern)..."
    docker compose up -d --build api frontend nginx
    success "Container gestartet."
}

installdb_from_answers() {
    local answers="$1"
    apply_answers_env "$answers"
    mkdir -p secrets
    chmod 700 secrets
    [ -s "$answers/secrets/Db__Password" ] || abort "secrets/Db__Password fehlt in den Antworten."
    write_answer_secret "$answers" Db__Password

    info "Starte Postgres..."
    docker compose --profile db up -d postgres
    for _ in $(seq 1 30); do
        if docker compose --profile db exec -T postgres pg_isready -U larp_art &>/dev/null; then
            success "Postgres ist bereit."
            return 0
        fi
        sleep 2
    done
    abort "Postgres wurde nicht rechtzeitig bereit: docker compose --profile db logs postgres"
}
