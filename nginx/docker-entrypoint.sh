#!/bin/sh
set -e

# Nur EMBED_FRAME_ANCESTORS ersetzen (explizite Variablenliste) — envsubst würde sonst auch
# nginx-eigene Variablen wie $host/$remote_addr/$api_backend im Template als leere Strings
# ersetzen und die Config kaputt machen.
envsubst '${EMBED_FRAME_ANCESTORS}' < /etc/nginx/nginx.conf.template > /etc/nginx/nginx.conf

exec nginx -g 'daemon off;'
