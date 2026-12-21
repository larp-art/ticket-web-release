# Larp Art — LARP Event Platform

Eine selbst gehostete Plattform zur Verwaltung von LARP-Veranstaltungen mit Ticketsystem, Bewerbungsworkflow und Content-Management.

---

## Tech Stack

| Bereich | Technologie |
|---|---|
| Backend | ASP.NET Core 10 Web API (Clean Architecture) |
| Frontend | React 19 + TypeScript + Vite 6 |
| Datenbank | PostgreSQL 16 via EF Core 9 + Npgsql |
| Auth | ASP.NET Core Identity + JWT Bearer |
| State / Fetching | TanStack Query + React Router 7 |
| Rich-Text-Editor | TipTap |
| PDF-Export | @react-pdf/renderer |
| Excel-Export | ClosedXML |
| Bilderspeicher | Cloudflare R2 (S3-kompatibel, AWSSDK.S3), Bildverarbeitung mit NetVips (libvips) |
| Deployment | Docker Compose + Nginx |
| Offline-Check-In | ASP.NET Core self-contained + SQLite (larpart-offline, separates Repository) |

---

## Architektur

Clean Architecture mit 4 Projekten:

```
src/
├── LarpArt.Domain/         Entities, Enums — keine Framework-Abhängigkeiten
├── LarpArt.Application/    Interfaces (IEmailService, IExportService, IR2StorageService ...)
├── LarpArt.Infrastructure/ EF Core DbContext, Services, Identity, Migrations
└── LarpArt.Api/            Controller, Program.cs

frontend/
└── src/
    ├── components/         Wiederverwendbare UI (Navbar, Footer, BlockEditor, ...)
    ├── context/            AuthContext (JWT-basiert, reaktiv)
    ├── pages/
    │   ├── admin/          Admin-Bereich (s. u.)
    │   ├── auth/           Login, Registrierung
    │   └── public/         Startseite, Events, Anmeldung, Buchungsportal
    └── types/              Typdefinitionen (Blocks, API-Typen)
```

---

## Features

### Öffentlicher Bereich

- **Veranstaltungsübersicht** mit Teilnahmekategorien, Preisen und Datumsbereich
- **Eventdetailseite** mit konfigurierbaren Inhaltsblöcken und Google Maps Einbettung
- **Anmeldeformular** — Stammdaten, Charaktertyp-Auswahl, Charakterbeschreibung und -bild
- **Zusatzbuchungen** — buchbar direkt im Anmeldeformular; mit Kapazitäts- und Wartelistensteuerung
- **Meine Buchung** — Ticketportal via E-Mail + Code: Status, Zusatzbuchungen, Bewerbungsstatus
- **Self-Service-Zusatzbuchungen** — Teilnehmer können nach der Anmeldung weitere Buchungen hinzufügen/entfernen (sofern freigegeben), inkl. Warteliste
- **Charakter-Bewerbungsformular** — für bewerbungspflichtige Charaktertypen; bis zu 3 Bilder + Rich-Text-Beschreibung (TipTap)
- **Bildergalerien** (`/galerien`) — Übersichtsseite + Detailseite mit Lightbox (yet-another-react-lightbox); Bilder aus Cloudflare R2, Thumbnails für schnelles Laden
- **Content-Seiten** (CMS) mit 3 Layout-Typen:
  - *Mit Bühne* — Hero-Bild + Inhaltsblöcke
  - *Einfach* — Titel + Inhaltsblöcke
- **Block-System** für Seiteninhalte: Fließtext, Bild, Zentrierter Text, Portrait-Kachel, Galerie aus Bildern der Mediathek (Kacheln oder Karussell), Bildergalerie (einbettbar per Slug), Veranstaltungsliste, Social Media, Widgets installierter Addons
- Kacheln in 4 Breiten (Voll / ½ / ⅓ / ¼), optional mit Rahmen
- **Navbar** und **Footer** vollständig über CMS steuerbar (Reihenfolge, Sichtbarkeit)

---

### Ticketsystem

- Mehrere Tickettypen pro Veranstaltung (Preise, Kapazitäten)
- Rate-Limiting: max. 3 Tickets pro Typ und Nutzer, max. 3 Bestellungen/Stunde pro IP
- Primär-/Sekundärwahl mit Warteliste
- Sondertickets mit Bewerbungspflicht (`RequiresApplication`)
- Bewerbungsstatus: Ausstehend → Genehmigt / Abgelehnt / Warteliste
- E-Mail-Benachrichtigungen bei Statusänderungen (Ticket + Bewerbung) über den konfigurierbaren E-Mail-Postausgang

---

### E-Mail-System

Das E-Mail-System arbeitet mit einem **Postausgang (Outbox)**: Mails werden zunächst in die Datenbank eingereiht und dann vom Hintergrundprozess gesendet.

**Modi pro E-Mail-Typ konfigurierbar:**
- *Sofort* — Mail wird innerhalb von Sekunden gesendet
- *Postausgang* — Mail wartet im Entwurfsmodus; ein Admin sendet sie manuell oder in Batches

**Konfigurierbare E-Mail-Typen:**
| Typ | Beschreibung |
|---|---|
| Anmeldebestätigung | Gesendet nach erfolgreicher Anmeldung |
| Zahlungsaufforderung | Link zum Bezahlen (manuell auslösbar je Teilnehmer) |
| Statusänderung | Bei Bestätigung, Warteliste, Stornierung |
| Bewerbungseingang | Bestätigung nach Einreichen der Charakter-Bewerbung |
| Bewerbungsentscheidung | Annahme / Ablehnung der Bewerbung |
| Bewerbungsanforderung | Aufforderung an Teilnehmer, eine Bewerbung einzureichen |

**E-Mail-Konfigurator:** Jeder Typ kann einzeln aktiviert/deaktiviert und auf Sofort oder Postausgang gestellt werden.

**Infomail-Broadcast:** Aus der Ticket-Verwaltung heraus kann eine vorgefertigte Infosammlung als Massen-E-Mail an alle oder nur neue Empfänger einer Veranstaltung versendet werden. Empfänger, an die der gleiche Broadcast bereits geschickt wurde, werden automatisch übersprungen.

---

### Infomail-System

Modulares System zum Erstellen personalisierter Informations-E-Mails für Teilnehmer.

- **Kategorien** — thematische Gruppen von Inhalten (z. B. „Unterkunft", „Verpflegung")
- **Elemente** — einzelne Inhaltsbausteine, typisiert als:
  - Checkbox (Teilnehmer hat etwas gebucht / nicht gebucht)
  - Radio (Auswahl aus mehreren Optionen; Auswahl eines Elements hebt andere auf)
- **Templates** — zusammengestellte Sammlung von Elementen; können bestimmten Tickettypen zugewiesen werden
- **Template-Teile** können mit Freitext und HTML angepasst werden
- **3-Spalten-Designer:** Kategorien (links) — Live-E-Mail-Vorschau mit realen Teilnehmerdaten (Mitte) — Element-Auswahl (rechts)
- **Vorschau pro Teilnehmer** in der Ticket-Verwaltung: Wie würde die Infomail für diese Person aussehen?
- **Broadcast** an alle oder nur neue Empfänger (s. E-Mail-System)

---

### Admin-Bereich

| Seite | Funktion |
|---|---|
| Dashboard | Ticketauslastung je Veranstaltung (Fortschrittsbalken) + 7-Tage-Aktivitätsdiagramm; Schnellzugriff auf alle Module |
| Veranstaltungen | Anlegen, bearbeiten, veröffentlichen; Charaktertypen-Auswahl pro Event |
| Event-Inhalte | Sortierbare HTML/Text-Blöcke pro Veranstaltung |
| Ticket-Verwaltung | Anmeldungen je Veranstaltung: Suche, Filter, Sortierung, Statusverwaltung, Bezahlfunktion, E-Mail-Aktionen, Infomail-Vorschau, Infomail-Broadcast |
| Druckerei | PDF-Export: Raumblätter (eine Seite pro Raum/Hütte, Name + Belegung + Namensliste); filterbare Teilnehmerlisten nach Ticketart und Charaktertyp |
| Excel-Export | Anmeldungen, Benutzer und Charakter-Bewerbungen als `.xlsx` downloadbar |
| Charakter-Bewerbungen | Bewerbungsdetail mit Bildern (Lightbox), Annehmen/Ablehnen, Notizfeld, E-Mail-Benachrichtigung |
| Charaktertypen | Verwaltung der Typen: Reihenfolge, Bewerbungspflicht; sichtbar im Anmeldeformular |
| Spielerverteilung | Drag-&-Drop-Zuweisung von Teilnehmern zu Räumen/Slots; Rückgängig-Stack (bis 50 Schritte) |
| Infomails | Kategorie-/Element-Verwaltung + visueller 3-Spalten-Designer für Templates |
| E-Mail-Postausgang | Übersicht aller eingereihten Mails; Einzeln oder alle senden, Entwürfe löschen |
| E-Mail-Konfigurator | Pro E-Mail-Typ: aktivieren/deaktivieren, Modus (Sofort / Postausgang) |
| Galerien | Bildergalerien aus Cloudflare R2: Scan/Import, Thumbnail-Generierung, Cache-Header-Fix |
| Seiten | CMS mit Block-Editor, Seitentypen (Home/Haupt/Unterseite), Menüreihenfolge per ▲/▼ |
| Locations | Standorte mit Google Maps Embed, Unterkunftstypen, Datei-Anhängen; Push-Funktion |
| Mediathek | Datei-Upload, Umbenennen, Sichtbarkeit, Löschen |
| Benutzer | Rollenzuweisung, Unlimited-Tickets-Flag, Excel-Export aller Benutzer |
| Rollen | Rollen anlegen/löschen, Modul-Berechtigungen, Tickettyp-Berechtigungsmatrix |
| Einstellungen | Site-URL, Logo/Favicon & Seitenname, E-Mail-Konfiguration, Analytics, Social-Links, Location-Hubs (larp-locations.eu), Partner-Kalender (Hexer-Charta) |

---

**Ticket-Verwaltung im Detail:**
- Textsuche nach Vor- und Nachname
- Filter: Ticketart, Status, Gruppe, Platz, Bewerbungsstatus
- Sortierbare Spalten: Name, Ticketart, Gruppe, Platz, Status, Datum
- Gruppen- und Platzzuweisung direkt in der Listenansicht (Zimmer/Hütte/Lager)
- Charaktertyp nachträglich änderbar
- Bezahlt-Schnellbuchung: ✓-Button setzt `paidAmount` auf den Endpreis in einem Klick
- Individuelle E-Mail-Aktionen je Teilnehmer: Bestätigung, Zahlungsaufforderung, Bewerbungsanforderung
- Infomail-Vorschau: Wie sieht das Template für diesen Teilnehmer aus?
- Infomail-Broadcast an alle oder nur neue Empfänger der Veranstaltung
- Status-Badges mit Klick-Filter
- Gruppen-Farbkodierung konfigurierbar

**Spielerverteilung im Detail:**
- Teilnehmer per Drag-&-Drop in Räume/Slots ziehen (Karten- und Listenansicht)
- Doppelklick auf einen zugewiesenen Teilnehmer entfernt die Zuweisung
- Rückgängig-Button (↩) macht den letzten Zug rückgängig (Stack bis 50 Einträge)
- Zuweisungen werden direkt auf `Registration.AssignedRoom` geschrieben

**Druckerei (PDF-Export) im Detail:**
- **Zimmer-/Hütten-Blätter:** Eine A4-Seite pro Raum; Raumname (30pt), Belegung (tatsächlich/Kapazität), Areal, darunter Namensliste mit Gruppe, Kategorie und Charaktername. Betten-Nummern (z. B. „Schwalbe (2/8)") werden automatisch zur Hütte zusammengefasst.
- **Teilnehmerlisten:** Filterbar nach Ticketart und Charaktertyp; Spalten: Ticketnummer, Name, Gruppe, Zimmer, Kategorie, Charaktertyp, Status
- Generierung erfolgt vollständig im Browser (kein Server-Request)

**Bildergalerien im Detail:**
- Bilder liegen in Cloudflare R2 (S3-kompatibel); öffentlicher Zugriff über Custom Domain oder R2.dev
- **Scan:** Liest alle Bilddateien im konfigurierten Bucket/Prefix und importiert neue Einträge — idempotent, jederzeit wiederholbar
- **Thumbnails:** Serverseitige Generierung (480px Breite, JPEG) in Batches von 10 Bildern mit automatischer Fortsetzung und Fortschrittsanzeige. Gespeichert unter `{prefix}/thumbs/`. Header `Cache-Control: public, max-age=31536000, immutable` wird beim Upload direkt gesetzt.
- **Cache-Fix:** Setzt `Cache-Control`-Header nachträglich auf bestehende Originale und Thumbs via S3-Copy (kein Re-Upload). Nötig für Bilder, die vor Einführung des Headers hochgeladen wurden.

**Location-Push im Detail:**

Der Push überträgt alle Locations einer Instanz an eine andere (inkl. Areale, Räume, Links und Dokument-Downloads).

Sicherheitsmodell:
- Der **Empfänger** öffnet den Push-Kanal in seinen Einstellungen → ein 256-bit-Zufallskey wird generiert
- Der Key wird dem Sender **out-of-band** mitgeteilt (z. B. per Signal oder E-Mail) — nie über die Plattform selbst
- Der Sender trägt Ziel-URL + Key in seine Einstellungen ein und startet den Push
- Der Empfänger kann den Key jederzeit neu generieren (= alter Zugang sofort gesperrt)
- HTTPS ist Pflicht — der Key ist im Transit sonst nicht geschützt

Was bewusst **nicht** implementiert ist: Domain-Whitelists. Server-zu-Server-Requests enthalten keine verifizierbaren Absender-Header (`Origin`/`Referer` werden von Servern nicht gesetzt) — eine Domain-Einschränkung wäre leicht zu umgehen und würde falsche Sicherheit erzeugen.

---

### Berechtigungssystem

Das Berechtigungssystem trennt **globale Rollenberechtigungen** (gelten für alle Ticketarten, inkl. Modul-Rechten) von **Tickettyp-Berechtigungen** (pro Ticketkategorie fein granulierbar). Die technische Umsetzung, die Policies und eine Checkliste zum Ergänzen neuer Rechte/Rollen stehen in [docs/permissions.md](docs/permissions.md).

**Built-in-Rollen** (Vorbelegung der Rollen-Matrix, jederzeit unter Einstellungen → Rollen änderbar):

| Rolle | Standardrechte |
|---|---|
| `Admin` | Vollzugriff inkl. Benutzerverwaltung und Rollenkonfiguration — unabhängig von der Matrix |
| `Ticketverwaltung` | Alle Anmeldungen sehen und bearbeiten (bestätigen/stornieren), Bewerbungen verwalten, Zahlungen als bezahlt markieren — bewusst ohne Veranstaltungen-bearbeiten |
| `Registrar` | Anmeldungen bestätigen/stornieren und Bewerbungen verwalten, für alle Ticketarten |
| `Kassenwart` | Bezahlt-Funktionen für alle Ticketarten |
| `Observer` | Lesezugriff auf alle Anmeldungen |
| `Editor` | Veranstaltungen, Seiten, Locations und Spielerverteilung bearbeiten |
| `EventManager` | Locations und Spielerverteilung verwalten, sieht alle Anmeldungen |
| `CheckIn` | Nur Check-In-Funktionen |
| `CheckInKeyUser` | Check-In-App wie `CheckIn`, zusätzlich Check-In-Key-User: in der App Kiosk-Modus schalten, Kiosk beenden, Gerät zurücksetzen, Geräte sperren. Wer zusätzlich den Web-Check-In nutzt, braucht auch die Rolle `CheckIn` |

**Modul-Berechtigungen** (pro Rolle frei konfigurierbar, wirken serverseitig — die eingebauten Rollen behalten ihren bisherigen Zugriff zusätzlich):
- Veranstaltungen bearbeiten
- Zahlungsempfänger (alle) bearbeiten
- Seitenstruktur bearbeiten
- Spielerverteilung verwalten
- Locations bearbeiten
- Infomails bearbeiten (Vorlagen, Testmail)
- Orga-Bereich und Orga-Finanzen
- Check-In-App nutzen, alle Ticketarten einchecken, Check-In-Konflikte lösen
- Check-In-Key-User: in der App Kiosk-Modus schalten, Kiosk beenden, Gerät zurücksetzen, Geräte sperren
- Zugangscode sehen (Schlüssel zu „Meine Buchung“)
- Dashboard sehen (Einstieg ins Backend)

Löschen (Veranstaltung, Zahlungsempfänger, Seite, Location) bleibt unabhängig davon Admin-exklusiv.

**Tickettyp-Berechtigungen** (pro Ticketkategorie und Rolle):

| Berechtigung | Beschreibung |
|---|---|
| Sehen | Anmeldungen dieser Ticketart einsehen |
| Bestätigen | Status auf „Bestätigt" setzen |
| Bewerbungen | Bewerbungen annehmen/ablehnen |
| Bezahlt | Zahlungsstatus setzen |
| Stornieren | Anmeldung stornieren |
| Alles | Überschreibt alle obigen |

Neue Rollen können im Admin-Bereich unter **Rollen** angelegt werden. Die Tickettyp-Berechtigungsmatrix öffnet sich pro Kategorie in der Event-Detailansicht über den „Berechtigungen"-Button.

**Zahlungsempfänger:** Standard-Empfänger global (Einstellungen → Zahlungsempfänger), pro Veranstaltung überschreibbar (Kachel „Zahlungsempfänger" in der Veranstaltungskonfiguration) und — falls im Event aktiviert — pro Teilnehmerkategorie. Zahlungsaufforderungen werden nur verschickt, wenn zusätzlich die **Text-Vorlage** einmal gespeichert wurde (Abschnitt „Inhalt + Vorschau").

---

### Offline-Check-In

Eigenständiges, self-contained Werkzeug für den Einlass vor Ort ohne (stabile)
Internetverbindung:

- Repository: `github.com/botanhimself/larpart-offline` (privat, gespiegelt auf
  `gitlab.larp-art.eu/Dom/larpart-offline`)
- Läuft als einzelne ausführbare Datei (Windows/Linux) mit lokaler SQLite-Datenbank,
  ausschließlich auf `127.0.0.1` — kein Docker, keine Installation nötig
- Spricht nur über zwei HTTP-Endpunkte dieser API (`GET /api/checkin/{slug}/snapshot`,
  `POST /api/checkin/{slug}/participants/{id}/checkin`), siehe `docs/offline-checkin.md`
- Check-Ins werden offline erfasst und automatisch synchronisiert, sobald wieder eine
  Verbindung besteht — kein Admin-Freigabe-Workflow nötig, da ein Check-In ein reiner
  Bool-Flip ohne Konfliktpotential ist
- Ersetzt einen früheren, nie umgesetzten Plan für eine separate Avalonia-Desktop-App

---


## Deployment

### Architektur (Einzelserver)

```
Internet  →  Port 443  →  Traefik (Let's Encrypt SSL)
                               ↓  proxy_pass
                          127.0.0.1:8090  →  Docker-Nginx
                                               ↓           ↓
                                             api:8080   frontend:80
                                               ↓
                                          postgres:5432 (intern)
```

Alle vier Container (`api`, `frontend`, `nginx`, optional `postgres`) laufen im selben Docker-Compose-Stack. **Traefik** terminiert TLS und leitet auf den Docker-Stack weiter.

---

### Voraussetzungen

| Anforderung | Mindestversion |
|---|---|
| Ubuntu / Debian Linux | 22.04 LTS empfohlen |
| Docker + Docker Compose Plugin | Docker ≥ 24 |
| Git | beliebig |
| DNS-Eintrag | A-Record der Domain zeigt auf Server-IP |

---

### Neuinstallation (CLI-Installer)

```bash
git clone https://gitlab.larp-art.eu/larp-art/release/tickets/release.git larp-art-tickets
cd larp-art-tickets
./scripts/install.sh
```

Bewusst das **Release-Repo** (öffentlich, kein Login nötig) statt des privaten Arbeits-Repos —
enthält denselben Installer, aber ohne interne CI-Konfiguration.

Führt interaktiv durch den kompletten Aufbau: Docker/Compose prüfen, `.env` anlegen, Secrets
erzeugen (`scripts/generate-secrets.sh` — DB-Passwort/JWT-Signierschlüssel (inkl. separatem
Offline-Check-In-Schlüssel)/zufällig, Admin-Passwort/E-Mail/Cloudflare-R2 interaktiv),
Komponenten auswählen (Datenbank/API/Frontend/interner Nginx — bei externer Datenbank auf einem
separaten Server bietet der Installer an, `scripts/installdb.sh` gleich per SSH dort
auszuführen), optional Domain + HTTPS vorbereiten (erzeugt `nginx/vhost.conf` aus
`nginx/vhost.conf.template` mit eingesetzter Domain/Port — die eigentliche Systempaket-
Installation von Nginx/Certbot bleibt ein bewusst manueller, vom Skript ausgegebener Schritt),
dann Container bauen und starten. Erneut ausführbar, z.B. um Domain/HTTPS nachträglich
einzurichten oder fehlende Secrets nachzutragen.

Passwörter/API-Keys landen dabei **nicht** in `.env`, sondern als einzelne Dateien unter
`secrets/` (Docker-Compose-Secrets) — siehe `secrets/README.md`. **Migration einer bereits
laufenden Installation:** nicht `generate-secrets.sh` verwenden, um `Db__Password` neu zu
erzeugen (passt dann nicht mehr zum laufenden Postgres-Container) — bestehende Werte unverändert
übernehmen, siehe `secrets/README.md`, Abschnitt "Migration einer bestehenden Installation".

---

### Cloudflare R2 einrichten (Bildergalerien)

1. **Bucket anlegen:** Cloudflare Dashboard → R2 → „Create bucket". Name frei wählbar (z. B. `larp-art-bilder`), Region: Auto.

2. **Öffentlichen Zugriff aktivieren:** Bucket → Settings → „Public Access" → Custom Domain eintragen (z. B. `bilder.deine-domain.de`) oder R2.dev-Subdomain aktivieren. Diese URL kommt als `CF_R2_PUBLIC_BASE_URL` in die `.env`.

3. **API-Token erstellen:** Dashboard → R2 → „Manage R2 API Tokens" → „Create API Token" → Permissions: **Object Read & Write** auf den Bucket. Access Key ID → `secrets/Cloudflare__R2AccessKey`, Secret Access Key → `secrets/Cloudflare__R2SecretKey` (oder in den Einstellungen, siehe unten).

4. **Account-ID:** Rechte Spalte im R2-Übersichts-Dashboard → „Account ID" → `CF_ACCOUNT_ID`.

   **Ohne `.env` und Secret-Dateien, im laufenden Betrieb:** Admin → Einstellungen → **R2-Buckets**. Dort lassen sich Anbieter,
   Account-ID, öffentliche Adresse und beide Schlüssel eintragen und testen; sie gelten sofort, ohne Neustart, und haben
   Vorrang vor `.env` und Secret-Dateien. Leere Felder übernehmen deren Wert (siehe `docs/bildspeicher.md`).

5. **Bilder hochladen:** Über das Cloudflare-Dashboard per Drag & Drop in den Bucket. Prefix = Unterordner, z. B. `wintergrafie/`. Danach in der Admin-Galerieverwaltung: **Scan → Thumbs → Cache**.

---

### Container-Übersicht

| Container | Aufgabe | Port (intern) |
|---|---|---|
| `postgres` | PostgreSQL 16 (nur mit `--profile db`) | 5432 |
| `api` | ASP.NET Core 10 Backend | 8080 |
| `frontend` | React-App, statisch via Nginx | 80 |
| `nginx` | Interner Reverse Proxy | → 127.0.0.1:**8090** |

---

### Updates einspielen

```bash
git pull origin main
docker compose --profile db up -d --build
```

---

### Erster Admin-Account

Beim Start legt die API einen Admin an, **solange es noch keinen Admin gibt** — bei jeder
Installation, auch ohne Installer:

| Aufgesetzt über | Login (E-Mail) | Startpasswort |
|---|---|---|
| `scripts/install.sh` | wird abgefragt (`SEED_ADMIN_EMAIL` in `.env`) | wird abgefragt oder zufällig erzeugt und angezeigt (`secrets/Seed__AdminPassword`) |
| ohne Installer (z.B. nur `docker compose up`) | `SEED_ADMIN_EMAIL`, sonst `admin@larp-art.eu` | zufällig, steht **einmalig im Log**: `docker compose logs api \| grep Startpasswort` |

Beim ersten Login muss ein eigenes Passwort gesetzt werden. Bis dahin sperrt die API alles außer
"Passwort ändern" (gilt auch nach "Passwort zurücksetzen" durch einen Admin). Ein festes
Standardpasswort gibt es bewusst nicht: es stünde in einer öffentlichen Doku, und jede Instanz
wäre bis zum ersten Login von jedem übernehmbar.

Ist die Seed-Adresse schon von einem Konto **ohne** Admin-Rolle belegt, wird es nicht automatisch
hochgestuft (sonst könnte sich jemand vorher mit dieser Adresse registrieren); die API schreibt
dann einen Fehler ins Log. Abhilfe: andere `SEED_ADMIN_EMAIL` setzen und neu starten.

### Installation auf neuem Server (Migration)

So wird die gesamte Instanz inklusive Datenbank auf einen anderen Server übertragen:

**Auf dem alten Server — Backup erstellen:**

```bash
# Datenbank sichern
docker exec larp-art-postgres-1 pg_dump -U larp_art larp_art > /tmp/larpdb.sql

# Backup + Konfiguration auf neuen Server kopieren
scp /tmp/larpdb.sql user@neuer-server:/tmp/
scp /opt/larp-art/.env user@neuer-server:/tmp/larp-art.env
rsync -av /opt/larp-art/uploads/ user@neuer-server:/opt/larp-art/uploads/
```

**Auf dem neuen Server:**

```bash
# Docker installieren
curl -fsSL https://get.docker.com | sh
usermod -aG docker $USER

# Repository klonen und Konfiguration einspielen
git clone https://gitlab.larp-art.eu/larp-art/release/tickets/release.git /opt/larp-art
cp /tmp/larp-art.env /opt/larp-art/.env

# Stack starten (DB wird leer initialisiert)
cd /opt/larp-art
docker compose --profile db up -d --build

# Datenbank wiederherstellen
docker exec -i larp-art-postgres-1 psql -U larp_art larp_art < /tmp/larpdb.sql
```

> Bilder in Cloudflare R2 sind cloud-seitig gespeichert und müssen nicht migriert werden.

---

### Komponentenauswahl (Multi-Host)

`api`, `frontend`, `nginx` und `postgres` müssen nicht alle auf demselben Server laufen.
`scripts/install.sh` fragt bei jedem Lauf einzeln ab, welche Komponenten auf dem jeweiligen Host
gestartet werden sollen — z. B. PostgreSQL auf einem separaten Datenbankserver (bietet dafür an,
`scripts/installdb.sh` gleich per SSH dort auszuführen und die Werte automatisch zu übernehmen),
`api`/`frontend`/`nginx` auf einem anderen.

Intern läuft das über explizite Service-Namen im selben `docker compose`-Aufruf, z. B.:

```bash
# Nur Datenbank auf diesem Server (Beispiel: separater DB-Server)
docker compose --profile db up -d --build postgres

# Nur App-Stack auf diesem Server, ohne lokale DB
docker compose up -d --build api frontend nginx
```

`nginx` muss dabei immer auf demselben Server wie `api`/`frontend` laufen (interne
Docker-DNS-Namensauflösung funktioniert nicht über Hosts hinweg).

**Auf dem Datenbank-Server:** `secrets/Db__Password` anlegen (`./scripts/generate-secrets.sh`),
dann wie oben nur `postgres` starten. Port 5432 darf **nicht** öffentlich im Internet offen
sein — nur im internen Netz zwischen den Servern.

**Auf dem Applikationsserver:** `DATABASE_URL` in `.env` auf die DB-Server-IP zeigen lassen —
bei einer extern verwalteten Datenbank kann der Connection-String hier weiterhin komplett
inkl. Passwort stehen (dann bleibt `secrets/Db__Password` auf diesem Server leer/ungenutzt):

```env
DATABASE_URL=Host=10.0.0.2;Port=5432;Database=larp_art;Username=larp_art;Password=...;SSL Mode=Require
```

Läuft der vorgelagerte Reverse Proxy (Host-Nginx/Certbot oder ein zentraler Proxy wie
Traefik) auf einem anderen Host als `nginx` selbst, zusätzlich `NGINX_BIND_ADDR` in `.env`
auf die LAN-IP des App-Servers setzen (Standard `127.0.0.1`, siehe `.env.example`).

---

### Nützliche Befehle

```bash
# Logs aller Container
docker compose logs -f

# Logs einzelner Container
docker compose logs -f api

# Container-Status
docker compose ps

# Datenbank-Backup
docker exec larp-art-postgres-1 pg_dump -U larp_art larp_art > backup_$(date +%Y%m%d).sql

# Datenbank-Restore
docker exec -i larp-art-postgres-1 psql -U larp_art larp_art < backup.sql

# Container neustarten (z. B. nach .env-Änderung)
docker compose --profile db up -d
```

---

## Entwicklung

### Backend starten

```bash
cd src/LarpArt.Api
dotnet run
```

### Frontend starten

```bash
cd frontend
npm install
npm run dev
```

### Migration hinzufügen

Manuelle Migrationen unter `src/LarpArt.Infrastructure/Migrations/` müssen zwingend folgende Attribute tragen, damit `MigrateAsync()` sie erkennt:

```csharp
[DbContext(typeof(AppDbContext))]
[Migration("20260101120000_MigrationName")]
public partial class MigrationName : Migration { ... }
```

---

## Geplant

- Community-Bereich
- Story- / Fanfiction-Bereich
- Datenbankbackup (pg_dump + Offsite)
