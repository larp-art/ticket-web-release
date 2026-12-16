#!/bin/sh
# Bindet ein per FAVICON_URL konfiguriertes Favicon in die ausgelieferte index.html ein.
#
# FAVICON_URL wird in docker-compose.yml aus der .env an den frontend-Container gereicht.
# Beispiele:  https://deine-domain.de/favicon.svg   oder   /uploads/favicon.png
# Leer  = kein Favicon (der Marker bleibt unveraendert stehen).
#
# Das nginx:alpine-Image fuehrt Skripte in /docker-entrypoint.d/ vor dem Start von nginx aus.
# Der Marker "<!-- favicon -->" bleibt erhalten, daher ist das Skript bei jedem
# Container(neu)start erneut anwendbar (idempotent).
# Kein "set -e": ein Fehler beim Favicon darf den Start des frontend-Containers nicht blockieren.

html=/usr/share/nginx/html/index.html
marker="<!-- favicon -->"
[ -f "$html" ] || exit 0

if [ -n "${FAVICON_URL:-}" ]; then
    link="<link rel=\"icon\" href=\"$FAVICON_URL\" />"
    echo "40-favicon.sh: Favicon gesetzt auf $FAVICON_URL"
else
    link=""
    echo "40-favicon.sh: FAVICON_URL nicht gesetzt - kein Favicon"
fi

# Alles bis einschliesslich des Markers behalten, den Rest der Zeile (ggf. ein zuvor
# eingesetztes <link>) durch den aktuellen Wert ersetzen. Ueber awk-Variable statt
# sed-Ersetzung, damit Sonderzeichen in der URL (z.B. & in signierten Links) unkritisch sind.
awk -v m="$marker" -v link="$link" '
    { i = index($0, m)
      if (i > 0) print substr($0, 1, i + length(m) - 1) link
      else       print $0
    }
' "$html" > "$html.tmp" && mv "$html.tmp" "$html" || rm -f "$html.tmp"
