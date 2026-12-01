# Offline-Check-In — API-Vertrag

> **Nachfolger in Arbeit:** Die neue Check-In-App (Desktop/Tablet) nutzt die Schnittstelle v2, siehe
> [checkin-app-api.md](checkin-app-api.md). Diese Beschreibung gilt für die bisherige Offline-App `larpart-offline`.

Die eigentliche Offline-Check-In-App ist **kein Teil dieses Repositories** — sie ist eine
unabhängige Erweiterung in einem eigenen Repository (`larpart-offline`), die
ausschließlich über die hier beschriebenen HTTP-Endpunkte mit dieser Anwendung
kommuniziert (Check-In, Statusänderung, Zahlung, Ticket-Neuanlage). Diese Seite
dokumentiert nur den API-Vertrag, den dieses Repo bereitstellt und einhalten muss —
Bedienung/Build der App selbst steht in deren eigenem README.

Derselbe `CheckInController` bedient zusätzlich die **Web-Check-In-Ansicht**
(`/admin/checkin`, React-Frontend dieses Repos) — eine schlanke Alternative zur
Offline-App für Türpersonal mit Internetzugang. Beide Wege teilen sich dieselben
Endpunkte und dieselbe Bezahlt-Regel (siehe `POST .../checkin` unten).

Der ursprüngliche, deutlich umfangreichere Offline-Plan für das Gesamtsystem
(Registrierungen, Spielerverteilung, Konfliktauflösung mit Admin-Freigabe) steht weiterhin
in `docs/offline-mode-plan.md` und ist von dieser (bewusst viel schmaleren) Check-In-Lösung
unabhängig.

## Endpunkte

### `GET /api/checkin/events`, `GET /api/checkin/{slug}/participants`, `GET /api/checkin/{slug}/categories`

`[Authorize(Roles = "Admin,Registrar,CheckIn")]`, Bearer-only. Liefern die Datengrundlage
für die Web-Check-In-Ansicht: veröffentlichte Veranstaltungen (inkl. Status-Zähler, analog
zu `TicketAdminController.GetEventsWithCounts`), die Teilnehmerliste eines Events
(gleiche Felder wie im Snapshot, siehe unten, inkl. `CharacterName`) bzw. dessen
Ticketkategorien (für das Schnellformular "Neue Anmeldung").

`GET .../participants` liefert bewusst **alle** nicht gelöschten Anmeldungen, unabhängig
vom Status (früher nur `Confirmed`/`Paid`/`PartialPayment`) — die Web-Ansicht filtert
nicht bestätigte/stornierte Anmeldungen standardmäßig clientseitig aus, bietet aber eine
Checkbox, um sie einzublenden. Das Bezahlt-Gate beim Check-In (siehe unten) bleibt davon
unberührt.

`ParticipantSnapshotDto` enthält zusätzlich `CategoryPrice` (Kategorie-Grundpreis) und
`DepositAmount` (aufgelöste Kaution — Kategorie-Override oder `Event.UniformDepositAmount`,
`null` wenn `Event.HasDeposit` aus ist) — damit können Web-Check-In-Detailansicht und
Offline-App-Detailansicht "Zu zahlen" (Grundpreis + Conzahlerzuschlag, sofern nicht
erlassen + Kaution) und "Bezahlt" anzeigen, ohne einen weiteren Serveraufruf.

### `GET /api/checkin/{slug}/config`

`[Authorize(Roles = "Admin,Registrar,CheckIn")]`, Bearer-only. Liefert die für den
**aufrufenden Nutzer** aufgelösten Zusatzrechte:
```json
{ "checkInCanCreateTickets": true, "checkInCanEditTickets": true }
```
Admin/Registrar bekommen hier immer `true`, unabhängig von den Event-Einstellungen — die
beiden Schalter (Veranstaltungskonfiguration → "Check-In-Konfiguration") wirken bewusst
nur auf Accounts mit ausschließlich der Rolle `CheckIn`. Die Web-Check-In-Ansicht blendet
danach "+ Neue Anmeldung" bzw. "Als bezahlt markieren"/Status-Änderungen aus, statt einen
403 erst beim Klick zu provozieren. Dieselbe Auflösung liefert `GetSnapshot` im Manifest
für die Offline-App (siehe unten).

### `GET /api/checkin/{slug}/snapshot`

`[Authorize(Roles = "Admin,Registrar,CheckIn")]`, Bearer-only (kein Offline-Token
akzeptiert — nur ein bereits online authentifizierter Nutzer darf einen neuen
Snapshot/Offline-Token ausstellen).

Liefert Teilnehmerliste (inkl. Adresse, Geburtstag, wichtige Info, zugewiesener
Platz/Hütte/Zimmer, Zahlbetrag, **alle Status** — siehe oben), Ticketkategorien (Name +
Preis) sowie ein 7 Tage gültiges, separat signiertes Offline-Token (`Jwt:OfflineSecret`,
siehe unten) als JSON-Datei zum Download. Die Offline-App filtert nicht
bestätigte/stornierte Anmeldungen ebenfalls nur clientseitig aus (gleiche Checkbox wie
in der Web-Ansicht).

Das Offline-Token gehört zum Konto, mit dem der Snapshot geladen wurde, und enthält dessen SecurityStamp. Der Server
vergleicht ihn **bei jeder Benutzung** mit dem Konto (`TokenRevocation`, dieselbe Prüfung wie beim normalen Login-Token).
Neues Passwort, neue E-Mail-Adresse, geänderte oder gelöschte Rollen, geänderte Zwei-Faktor-Anmeldung oder ein gelöschtes
Konto machen es sofort ungültig (`401`), ebenso fehlt Tokens von vor dieser Änderung der SecurityStamp. Die Offline-App
behält dann alle noch nicht übertragenen Änderungen und zeigt an der Zeile „Token ungültig oder abgelaufen — bitte erneut
anmelden“. So geht es weiter: **„Neuen Snapshot laden“**, anmelden, **dieselbe Veranstaltung** wählen und die Warnung zu
offenen Änderungen mit **„Trotzdem laden“** bestätigen; danach überträgt die App sie mit dem neuen Token. Nie vorher eine andere
Veranstaltung laden oder die lokale Datenbank löschen, sonst gehen die offenen Änderungen verloren. Konten mit
Zwei-Faktor-Anmeldung kann diese App nicht anmelden (sie kennt den zweiten Schritt nicht).

`Manifest.CheckInCanCreateTickets`/`CheckInCanEditTickets` sind dieselbe pro Nutzer
aufgelösten Booleans wie bei `GET .../config` (siehe oben) — zum Zeitpunkt des
Snapshot-Pulls berechnet und lokal gespeichert, damit die Offline-App "+ Neues Ticket"
bzw. Status-/Zahlungs-Aktionen für reine `CheckIn`-Accounts konsistent zur Web-Ansicht
aus-/einblendet.

`Manifest.ApiBaseUrl` (die Adresse, gegen die die Offline-App später synct) wird bewusst
aus `SiteSettings.SiteUrl`/`Email:SiteUrl` gebildet, **nicht** aus `Request.Scheme`/
`Request.Host` — hinter Traefik/nginx terminiert TLS vor Kestrel, ohne
`ForwardedHeaders`-Middleware meldet Kestrel die interne Verbindung als `http` statt
`https`. Ein daraus gebautes `http://…`-`ApiBaseUrl` führt beim Sync zu einem
Redirect auf `https://…`, der POST-Anfragen zu GET degradiert → `405 Method Not
Allowed` bei jedem Sync-Versuch. Derselbe `SiteUrl`-Mechanismus, den auch die
E-Mail-Links (`BuildUrlsAsync` in `RegistrationsController.cs`) verwenden.

### `POST /api/checkin/{slug}/participants/{id}/checkin`

`[Authorize(AuthenticationSchemes = "Bearer,Offline", Roles = "Admin,Registrar,CheckIn")]`
— akzeptiert zusätzlich zum normalen Login-Token auch das separat signierte
Offline-Token. Idempotent (`if (!reg.CheckedIn) { … }`) — beliebig oft und von beliebig
vielen Geräten unabhängig voneinander aufrufbar, ohne Konfliktrisiko.

**Bezahlt-Gate**: Ein Check-In wird nur ausgeführt, wenn `reg.Status == "Paid"` ist —
andernfalls `409 Conflict` mit `{ error: "Ticket ist nicht bezahlt." }`, ohne den Zustand
zu ändern. Gilt für alle Aufrufer gleichermaßen (Web-Check-In-Ansicht und Offline-App),
da die Prüfung zentral im Controller sitzt, nicht in einem der Clients. Bereits
eingecheckte Teilnehmer sind vom Gate nicht betroffen (Idempotenz-Zweig oben). Die
Antwort enthält zusätzlich `Status`, damit Clients ihren lokalen Zustand ohne
Zusatzaufruf abgleichen können.

### `DELETE /api/checkin/{slug}/participants/{id}/checkin`

`[Authorize(AuthenticationSchemes = "Bearer,Offline", Roles = "Admin,Registrar")]` — bewusst
ohne die Rolle `CheckIn` (wie schon online: Auschecken/Korrektur ist eine sensiblere
Aktion als reines Einchecken). Die Offline-App nutzt das für "Auschecken" in der
Detailansicht; Ein-/Auschecken teilen sich lokal denselben Pending-Zustand, der Sync
entscheidet anhand des aktuellen `CheckedIn`-Werts, ob POST oder DELETE aufgerufen wird.

### `POST /api/checkin/{slug}/participants/{id}/mark-paid`

`[Authorize(AuthenticationSchemes = "Bearer,Offline", Roles = "Admin,Registrar,CheckIn")]`.
Implementiert (aus Wiederverwendungsgründen — `BuildPriceItems`,
`LoadSelfServiceAddonIdsAsync`, `QueueStatusEmailAsync` liegen dort bereits) in
`RegistrationsController.MarkPaidAtCheckIn`, über einen absoluten Routen-Override
(`~/api/checkin/...`) neben `CheckIn`/`UndoCheckIn` erreichbar. Body: `{
"waiveSurcharge": bool }`.

Dedizierter Endpunkt für "Am Check-In als bezahlt markieren" — bewusst **getrennt** vom
generischen `PATCH .../status`, das unverändert bleibt und nie einen Zuschlag berechnet.
Hat die Ticketkategorie einen aktiven **Conzahlerzuschlag**
(`EventParticipantCategory.HasOnSitePaymentSurcharge`/`OnSitePaymentSurchargeAmount`,
in der Veranstaltungskonfiguration je Kategorie einstellbar), wird dieser Betrag auf den
über `BuildPriceItems` berechneten Grundpreis aufgeschlagen und in `PaidAmount`
gespeichert — außer `waiveSurcharge: true` wird übergeben (Check-In-Personal erlässt den
Zuschlag im Einzelfall). Ist zusätzlich `Event.HasDeposit` aktiv, wird die aufgelöste
**Kaution** (Kategorie-Override `EventParticipantCategory.DepositAmount` oder
`Event.UniformDepositAmount` als Fallback) ebenfalls aufaddiert — dafür gibt es **keinen**
Erlass-Schalter. Setzt `Status = "Paid"` und löst dieselbe Bezahlt-E-Mail wie
`UpdateStatus` aus. Antwort: `{ status, paidAmount, surchargeApplied }`.

Zusätzlich serverseitig geprüft: `IsCheckInOnlyRole()` (nur Rolle `CheckIn`, kein
Admin/Registrar) + `!reg.Event.CheckInCanEditTickets` → `403 Forbidden`, bevor überhaupt
gerechnet wird.

### `PATCH /api/events/{slug}/registrations/{id}/status`, `.../paid-amount`

`[Authorize(AuthenticationSchemes = "Bearer,Offline")]` (ohne feste Rollenliste — die
eigentliche Berechtigung prüft `HasTicketPermissionAsync` weiterhin pro
Ticketkategorie, unabhängig vom Auth-Schema). Dieselben Endpunkte, die auch die normale
Ticket-Verwaltung nutzt — die Offline-App reicht nur die Absicht weiter, alle
Geschäftsregeln (Berechtigung, E-Mail-Versand bei Statuswechsel) laufen serverseitig
identisch zu einer Online-Aktion. **Berechnet nie einen Conzahlerzuschlag oder Kaution**
— das ist bewusst dem dedizierten `mark-paid`-Endpunkt oben vorbehalten, damit eine
normale Vorab-Zahlung (Registrar/Kassenwart trägt eine Überweisung ein) niemals fälschlich
einen Zuschlag/eine Kaution bekommt. Ebenfalls durch `IsCheckInOnlyRole()` +
`CheckInCanEditTickets` gegated (gleiche Prüfung wie bei `mark-paid`).

### `POST /api/events/{slug}/registrations`

Unverändert **öffentlich/anonym** — kein Auth-Schema-Zusatz nötig. Einzige Besonderheit:
ein **global geteiltes** Rate-Limit von 5 Anfragen/5 Minuten über die *gesamte* Plattform
(`Program.cs`, Limiter `"registration"`, nicht pro IP). Die Offline-App berücksichtigt das
beim Sync bewusst (nur eine Neuanlage pro Sync-Durchlauf, `429` löst kein Fehlerbild aus,
sondern einen automatischen erneuten Versuch beim nächsten Tick) — das ist reines
Client-Verhalten, keine Änderung an diesem Endpunkt.

Der Grundgedanke, warum das ohne Admin-Freigabe-Workflow auskommt: die Offline-App
erzwingt nie selbst eine Geschäftsregel, sondern reicht Änderungen 1:1 an diese
bestehenden Endpunkte weiter — dieselbe Prüfung, dieselben Nebenwirkungen wie online.

## Konfiguration

`Jwt:OfflineSecret` (Umgebungsvariable `JWT_OFFLINE_SECRET`) — eigener Signierschlüssel,
getrennt von `Jwt:Secret`, siehe `.env.example`. Ein verlorener Feld-Laptop mit einem
gültigen Offline-Token darf dadurch nicht den normalen Produktions-Login kompromittieren.

## Warum getrennte Repositories

- Die Offline-App braucht kein Abbild des vollen Postgres-Domain-Modells — nur die
  wenigen Felder, die der Check-In-Bildschirm anzeigt. Ein gemeinsames Repo/Schema hätte
  bedeutet, dass jede künftige EF-Migration hier doppelt gepflegt werden müsste.
- Klare Trennung: Änderungen an dieser API sind bewusst rückwärtskompatibel zu halten,
  da die Offline-App unabhängig davon veröffentlicht und aktualisiert wird.
