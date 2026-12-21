# nginx/addons/

nginx-Routen der installierten Addons, eine Datei je Addon (`<addon>.conf`), z. B. `shop.conf` für die kurzen Adressen
des Shops unter `/shop/`. `nginx.conf.template` bindet sie im `server`-Block per `include /etc/nginx/addons/*.conf;` ein,
der Ordner ist schreibgeschützt in den nginx-Container gemountet (`docker-compose.yml`). Derselbe Aufbau wie in
larp-art-base, eine Addon-Datei passt also in beide.

- Die `.conf`-Dateien legen die Skripte der Addons an (beim Shop `scripts/kurze-adressen.sh`). Sie sind **nicht
  versioniert** (`.gitignore`), ein Update der Instanz lässt sie in Ruhe und `git status` bleibt sauber.
- Inhalt: nur `location`-Blöcke (Server-Kontext). Kein envsubst, nginx-Variablen bleiben erhalten.
- Die API per `set $var api:8080;` + `proxy_pass http://$var;` ansprechen (lazy über den `resolver` der Vorlage).
- Ohne eigene `add_header`-Zeilen gelten die Kopfzeilen des Servers (CSP, HSTS usw.). Wer eigene setzt, muss alle
  wiederholen, wie im Block `/api/`.
- Nach einer Änderung: `docker compose exec nginx nginx -t && docker compose exec nginx nginx -s reload`.
