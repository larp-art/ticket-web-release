#!/bin/sh
set -e

# Nur EMBED_FRAME_ANCESTORS ersetzen (explizite Variablenliste) — envsubst würde sonst auch
# nginx-eigene Variablen wie $host/$remote_addr/$api_backend im Template als leere Strings
# ersetzen und die Config kaputt machen.
envsubst '${EMBED_FRAME_ANCESTORS}' < /etc/nginx/nginx.conf.template > /etc/nginx/nginx.conf

# Vertraute Proxys für X-Forwarded-For (siehe nginx.conf.template). Leer = private Netze, Docker und localhost — passt zu
# Host-Nginx auf demselben Server und zu einem Reverse Proxy im LAN. Wer die genauen Adressen kennt, trägt nur diese ein
# (z. B. "192.168.1.10 192.168.1.11"); "none" = keinem Proxy vertrauen (nginx steht direkt im Netz).
TRUSTED="${TRUSTED_PROXIES:-127.0.0.1/32 10.0.0.0/8 172.16.0.0/12 192.168.0.0/16 ::1/128 fc00::/7}"
: > /etc/nginx/real-ip.conf
if [ "$TRUSTED" != "none" ]; then
    for net in $TRUSTED; do
        case "$net" in
            *[!0-9a-fA-F:./]*|"") echo "TRUSTED_PROXIES: ungueltiger Eintrag '$net' wird ignoriert" >&2 ;;
            *.*.*.*|*:*) echo "set_real_ip_from $net;" >> /etc/nginx/real-ip.conf ;;
            *) echo "TRUSTED_PROXIES: ungueltiger Eintrag '$net' wird ignoriert" >&2 ;;
        esac
    done
fi

exec nginx -g 'daemon off;'
