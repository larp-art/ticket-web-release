# Secrets

Jede Datei in diesem Ordner enthält **genau einen Wert, ohne Zeilenumbruch am Ende, ohne
Anführungszeichen** — reiner Dateiinhalt = der Secret-Wert. Docker Compose mountet jede Datei
als `/run/secrets/<Dateiname>` in die Container, die sie laut `secrets:`-Liste im jeweiligen
Service in `docker-compose.yml` bekommen. Die Dateien selbst werden **nicht** committet (siehe
`.gitignore`) und sollten `chmod 600` haben.

## Warum nicht einfach in .env?

`.env`-Werte landen 1:1 in der Prozessumgebung der Container — sichtbar für jeden mit
`docker inspect`/`docker compose config` oder Lesezugriff auf `/proc/<pid>/environ`, und die
`.env`-Datei selbst liegt im Klartext auf der Platte. Dateibasierte Compose-Secrets sind dagegen
nur für den Prozess sichtbar, der die Datei tatsächlich öffnet — kein Klartext-Passwort in
`docker inspect`, kein Copy-Paste-Risiko beim Debuggen.

## Welche Dateien werden erwartet

| Datei | Inhalt | Woher |
|---|---|---|
| `Db__Password` | Postgres-Passwort | zufällig generiert |
| `Jwt__Secret` | JWT-Signierschlüssel (≥32 Zeichen) | zufällig generiert |
| `Jwt__OfflineSecret` | Signierschlüssel NUR für Offline-Check-In-Tokens (siehe docs/offline-checkin.md) | zufällig generiert |
| `Seed__AdminPassword` | Start-Passwort des ersten Admin-Accounts (nur beim ersten Start gebraucht) | selbst wählen oder vom Skript zufällig erzeugen lassen |
| `Email__Password` | SMTP-Passwort | vom E-Mail-Provider |
| `Cloudflare__R2AccessKey` | R2 API Access Key | Cloudflare-Dashboard |
| `Cloudflare__R2SecretKey` | R2 API Secret Key | Cloudflare-Dashboard |
| `Licensing__Key` | Lizenzschlüssel der Instanz (`LART-…`), leer = „nicht lizenziert“ (Hinweis, keine Sperre). Alternativ unter Einstellungen → Lizenz eintragen (hat Vorrang). **Datei muss existieren** | larp-art.eu |

Der Doppelunterstrich im Dateinamen ist Absicht: der `KeyPerFile`-Configuration-Provider in
`Program.cs` löst ihn genauso wie bei Umgebungsvariablen zu `:` auf (`Jwt__Secret` →
Config-Key `Jwt:Secret`) — dieselbe Namenskonvention wie die verbleibenden, nicht-geheimen
Werte in `docker-compose.yml`/`.env`.

`Db__Password` gilt nur für den internen Postgres-Container. Bei externer Datenbank stattdessen
`DATABASE_URL` in `.env` mit dem kompletten, dort schon selbst verwalteten Connection-String
setzen (siehe `.env.example`) — `secrets/Db__Password` wird dann nicht gebraucht (Datei muss
trotzdem existieren, darf aber leer bleiben).

## Anlegen (Neuinstallation)

```bash
./scripts/generate-secrets.sh
```

Generiert `Db__Password`, `Jwt__Secret` und `Jwt__OfflineSecret` zufällig, fragt interaktiv nach
den übrigen (externen) Werten. Erneut ausführbar — überschreibt nur Dateien, die noch fehlen,
fragt vorher nach falls schon welche existieren.

## Migration einer bestehenden Installation

**Update von einer Version ohne diesen Mechanismus?** NICHT einfach `generate-secrets.sh`
ausführen — das würde ein frisches, zufälliges `Db__Password` erzeugen, das nicht mehr zum
Passwort passt, das im laufenden Postgres-Container schon fest hinterlegt ist (Postgres
übernimmt `POSTGRES_PASSWORD`/`_FILE` nur beim allerersten Start eines leeren Datenverzeichnisses
— ein späteres Ändern der Secret-Datei aktualisiert das in Postgres gespeicherte Passwort NICHT,
die App würde sich dann aussperren). Stattdessen die **bestehenden** Werte aus der aktuellen
`.env` unverändert in die neuen Dateien übernehmen — mit dem Nutzer, unter dem bei dir
`docker compose` normalerweise läuft:

**Vorsicht bei `source .env`:** enthält `DATABASE_URL` Semikolons (Npgsql-Connection-String-
Syntax) und ist in der `.env`-Datei nicht in Anführungszeichen gesetzt, zerlegt Bash das beim
`source` an jedem `;` in mehrere einzelne Befehle/Variablenzuweisungen — `$DATABASE_URL` enthält
danach nur noch das erste Segment (z. B. `Host=...`), der Rest landet in eigenen,
gleichnamigen Shell-Variablen. Ein `echo "$DATABASE_URL" | grep Password=` erkennt eine externe
DB dadurch NICHT zuverlässig. Stattdessen die Zeile direkt aus der Datei lesen:

```bash
cd <installations-verzeichnis>
source .env

if grep -io "^DATABASE_URL=.*" .env | grep -qi "Password=\|Pwd="; then
  DB_PW=""   # externe DB — Passwort steckt schon in DATABASE_URL, secrets/Db__Password bleibt leer
else
  DB_PW="${DB_PASSWORD:-$POSTGRES_PASSWORD}"
fi

mkdir -p secrets && chmod 700 secrets

write_secret() {
  printf '%s' "$2" > "secrets/$1"
  chmod 600 "secrets/$1"
}

write_secret Db__Password            "$DB_PW"
write_secret Jwt__Secret             "$JWT_SECRET"
write_secret Jwt__OfflineSecret      "$JWT_OFFLINE_SECRET"
write_secret Seed__AdminPassword     "$SEED_ADMIN_PASSWORD"
write_secret Email__Password         "$EMAIL_PASSWORD"
write_secret Cloudflare__R2AccessKey "$CF_R2_ACCESS_KEY"
write_secret Cloudflare__R2SecretKey "$CF_R2_SECRET_KEY"
write_secret Licensing__Key          "$LICENSE_KEY"

ls -la secrets/
```

Erst danach `docker compose up -d --build` mit dem neuen Stand laufen lassen — vorher gehen die
Container mit "no such file or directory" für die fehlenden Secret-Dateien nicht hoch.
