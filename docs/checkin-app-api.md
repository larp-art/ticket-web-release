# Check-In-App: API v2

Schnittstelle für die neue Check-In-App (Desktop/Tablet, Repo `larp-art/instances/ticket-desktop/Larp-Art-Desktop`).
Sie läuft neben der alten Check-In-API (`/api/checkin/...`, Web-Check-In und `larpart-offline`), bis die alte
Offline-App abgelöst ist. Implementierung: `CheckInV2Controller`, Regeln in `Services/CheckInSyncService.cs`.

## Grundprinzip

Die App arbeitet immer auf ihrer lokalen Datenbank. Jede Aktion wird als **Operation** gespeichert und,
sobald Internet da ist, hochgeladen. Online wartet die App auf die Antwort (Doppel-Check-ins werden sofort
abgelehnt), offline sammelt sie die Operationen und lädt sie später hoch. Was der Server dann nicht
automatisch anwenden kann, hält er als **Konflikt** zurück.

## Versionsvertrag

`GET /api/checkin/v2/contract` (ohne Anmeldung) → `{ "version": 1, "minAppVersion": "1.0.0", "serverVersion": null }`.
`version` ist die Vertragsnummer der Schnittstelle (`CheckInApiContract.Version`), `minAppVersion` die kleinste App-Version,
die dieser Server annimmt. Die App fragt das vor dem Einrichten und beim Abgleich ab und zeigt „Update nötig“, wenn die
Nummer größer ist als die, die sie kennt, oder sie selbst älter ist als `minAppVersion`. Server ohne diesen Endpunkt (404)
gelten als passend.

Jede Änderung an dieser Schnittstelle (Routen, Anfrage- und Antwortformen, Signatur, diese Datei) erkennt der Test
`CheckInContractTests` über `docs/checkin-api.lock`; danach `scripts/checkin-contract-update.sh` — mit `--bump`, wenn die App
angepasst werden muss (dann zuerst die neue App veröffentlichen, danach dieses System ausrollen).

## Anmeldung und Geräte

1. **Login** wie auf der Webseite: `POST /api/auth/login` → Web-JWT. Alle v2-Endpunkte verlangen das Recht
   „Check-In-App nutzen“ (Rollen-Matrix, `CanUseCheckInApp`). `GET …/events` listet nur aktuelle, veröffentlichte
   Veranstaltungen, in denen die Person mindestens eine Ticketart einchecken darf.
2. **Gerät einrichten** (nur mit Web-JWT): `POST /api/checkin/v2/events/{slug}/devices` `{ "name": "Laptop Einlass" }`
   → `{ deviceId, deviceSecret }`. Nur für solche Veranstaltungen (sonst `403 no_event_rights`). Das Geheimnis zeigt der
   Server nur dieses eine Mal; gespeichert wird ein Hash. Ein Gerät gehört zu genau einer Veranstaltung.
3. Ab jetzt schickt die App bei jedem Aufruf den Header **`X-CheckIn-Device: {deviceId}.{deviceSecret}`**.
4. **Sitzung** je Person (nur mit Web-JWT, Passwort-Login): `POST …/events/{slug}/sessions` → Rechte je Ticketart
   (`checkIn`, `edit`, `walkIn`, `manage`), `canResolveConflicts`, `canManageDevice`, `expiresAt` (7 Tage) sowie
   - **`token`**: Check-In-Token. Die App verwirft danach das Web-JWT und nutzt nur noch dieses. Es gilt ausschließlich für
     `/api/checkin/v2` und nur zusammen mit dem Header dieses Geräts (sonst `401 session_required`); Passwortwechsel oder
     Rollenänderung machen es ungültig. Snapshot, Änderungen und Operationen nehmen **nur** dieses Token an.
   - **`signingKey`**: Sitzungsschlüssel (Base64, 32 Byte). Die App speichert ihn nur mit der PIN verschlüsselt und
     signiert damit jede Operation (siehe unten). Offline-Operationen einer Person werden nur angenommen, wenn ihr Zeitpunkt
     in eine ihrer Sitzungen auf diesem Gerät fällt (±10 Minuten Uhrentoleranz, höchstens 7 Tage alt) **und** die Signatur
     mit dem Schlüssel dieser Sitzung stimmt — egal, wer später hochlädt (der Hochladende wird zusätzlich protokolliert).
5. **Gerät sperren**: `DELETE …/devices/{id}` (wer es eingerichtet hat, wer Konflikte lösen darf oder Check-In-Key-User).
   Danach antwortet der Server dem Gerät mit `401 device_revoked`.

## Rechte

| Recht | Wirkung |
|---|---|
| Rollen-Matrix „Check-In-App nutzen“ | Zugang zur App überhaupt |
| Rollen-Matrix „Alle Ticketarten einchecken“ oder Ticketart → Berechtigungen → „Einchecken“ | Einchecken und Bezahlen an der Tür für diese Ticketarten („Stapel“, z.B. ein Lager) |
| Ticketart verwalten (Bestätigen) **oder** Kachel „Check-In“: „Check-In darf Tickets bearbeiten“ | Felder ändern (außer E-Mail und Ticketart), Check-in zurücknehmen |
| Ticketart verwalten (Bestätigen) | zusätzlich E-Mail-Adresse und Ticketart ändern (`manage`) |
| Ticketart verwalten **oder** Kachel „Check-In“: „Neuanmeldungen vor Ort erlauben“ | Neuanmeldung an der Tür |
| Rollen-Matrix „Check-In-Konflikte lösen“ | Konflikte ansehen und auflösen, alle Geräte sehen und sperren |
| Rollen-Matrix „Check-In-Key-User“ | Geräte sperren; in der App Kiosk schalten, im Kiosk beenden, Gerät zurücksetzen (prüft die App) |

Admin darf alles. Die eingebauten Rollen CheckIn, CheckInKeyUser, Registrar und Ticketverwaltung sind vorbelegt
(Registrar/Ticketverwaltung auch mit Konflikte lösen, CheckInKeyUser mit Check-In-Key-User). Rechte prüft der Server bei jeder Operation
mit dem **aktuellen** Stand der Rollen, nicht dem Stand der Sitzung.

## Daten

- `GET …/snapshot` → `{ cursor, serverTime, event, registrations[] }` — **die ganze Veranstaltung**, auf jedem
  Gerät gleich. Was der angemeldeten Person nicht erlaubt ist, blendet die App aus.
- `GET …/changes?cursor=…` → `{ cursor, event, registrations[], removed[] }` — vollständige Datensätze aller seit
  dem Cursor geänderten Anmeldungen (auch Änderungen aus dem Web oder aus Addons). Antwort `410 snapshot_required`:
  Snapshot neu laden (Cursor ungültig oder älter als 8 Tage).
- `event` enthält Ticketarten mit Preis, Kapazität/Belegung, Barzahlerzuschlag und Kaution, dazu die Schalter der
  Kachel „Check-In“ und `ticketCodeFormat`.
- `registrations[].code` ist die 40-stellige Ticketkennung (QR-Code/Strichcode, siehe `Domain/Entities/TicketCode.cs`);
  `price` ist der Ticketpreis inkl. Zusatzbuchungen und Rabatt, ohne Zuschlag und Kaution.

### Wegweiser (ab App 1.1)

- `event.checkInMap` (fehlt bei älteren Servern = aus): Wegweiser in der App eingeschaltet (Kachel „Check-In“).
- `GET …/wayfinding` → `{ areas[], places[] }`, nur bei eingeschaltetem Wegweiser, sonst `404 wayfinding_off`. Antwort mit
  `ETag`; mit `If-None-Match` kommt `304`, solange sich nichts geändert hat. Ältere Server ohne den Endpunkt antworten `404`.
  - `areas[]`: `{ id, name, imageUrl, plan, rooms[] }` — Areal der Spielerverteilung. `imageUrl` relativ zur Instanz
    (`/uploads/…`, ohne Anmeldung abrufbar), `plan` der gezeichnete Lageplan im Format des Editors
    (`frontend/src/utils/sitePlan/types.ts`) oder `null`, `rooms[]` = `{ id, name, x, y }` der Zimmer auf der Karte.
  - `places[]`: `{ registrationId, areaId, label, x, y, roomId, shapeId }` — Platz einer Anmeldung: Bett in einem Zimmer
    (`roomId`) oder Platz auf dem Plan (`shapeId` = gezeichneter Platz, sonst frei). `label` wie `assignedRoom`.
  - `x`/`y` in Prozent der Kartenfläche: mit `plan` dessen Fläche (`width` × `height`, das Bild darin eingepasst und um
    `imageStretch` senkrecht gestreckt), sonst das Bild. Ohne `x`/`y` liegt das Zimmer nicht auf der Karte.

Der Cursor ist `{xmin}.{unixzeit}`: das Änderungsprotokoll (`CheckInChanges`, per Datenbank-Trigger gefüllt) wird nach
Transaktionsnummer gelesen. Dadurch gehen auch Änderungen langsamer Transaktionen nicht verloren; einzelne Datensätze
können doppelt kommen, die App überschreibt dann einfach mit dem neuen Stand.

## Operationen

`POST …/operations` `{ "operations": [ … ] }` (höchstens 500, werden in dieser Reihenfolge angewendet):

```json
{ "id": "GUID der App", "userId": "…", "type": "CheckIn", "registrationId": "…",
  "clientTime": "2027-06-01T09:14:00Z", "offline": true, "data": { … } }
```

| `type` | `data` | Recht |
|---|---|---|
| `CheckIn` | — | einchecken |
| `UndoCheckIn` | — (hebt auch eine Abreise auf) | bearbeiten |
| `CheckOut` | `{ depositReturned, depositNote }` — Abreise; Pflicht, wenn an der Tür Kaution kassiert wurde (`paidDeposit`, noch nicht abgerechnet): `depositReturned` 0 … Kaution, bei weniger als der vollen Kaution ist `depositNote` (Grund) Pflicht. Erneutes `CheckIn` nach der Abreise = Wiederkehr | einchecken |
| `MarkPaid` | `{ amount, waiveSurcharge, expectedStatus }` — `amount` = kassierter Gesamtbetrag inkl. Zuschlag/Kaution | einchecken |
| `SetFields` | `{ fields: { "assignedRoom": { "old": "…", "new": "…" }, … } }` — erlaubt: firstName, lastName, email, importantInfo, assignedRoom, assignedGroup, characterName, participantCategoryId | bearbeiten |
| `CreateWalkIn` | `registrationId` vergibt die App; `{ categoryId, firstName, lastName, email, birthDate, address, importantInfo, agbAccepted, payment: { amount, waiveSurcharge }, checkIn }` | Neuanmeldung |

**Signatur** (`signature`, Base64): HMAC-SHA256 mit dem `signingKey` der Sitzung über
`{id:N}|{userId:N}|{type}|{registrationId:N oder leer}|{clientTime in Unix-Millisekunden}|{data}` (ohne `offline` — das setzt die App nachträglich, wenn das Netz fehlt) — `data`
kompakt serialisiert (System.Text.Json, Standardoptionen), leer wenn ohne Daten. Ohne gültige Signatur: `Rejected BadSignature`.

Antwort je Operation: `{ id, result, code, message, registration }` mit `result` =
`Applied` | `Duplicate` (war schon so) | `Conflict` (zurückgehalten) | `Rejected`. `registration` ist der aktuelle
Serverstand — die App übernimmt ihn immer. Eine erneut gesendete Operation (gleiche `id`) bekommt das gespeicherte
Ergebnis; Wiederholen nach Verbindungsabbruch ist also gefahrlos.

**Online (`offline: false`) gibt es keine Konflikte**, nur `Rejected` — der Helfer sieht das Problem sofort.

| Konflikt (`code`) | Wann |
|---|---|
| `DoubleCheckIn` | Ticket war schon eingecheckt (zwei Geräte offline) — Ticket bleibt eingecheckt, Hinweis auf Mehrfachnutzung |
| `NotPaid`, `TicketInvalid`, `StatusChanged` | Ticket inzwischen unbezahlt, storniert, übertragen, gelöscht oder Status anders als erwartet |
| `AlreadyPaid`, `AmountMismatch` | Schon bezahlt (anderer Betrag) bzw. kassierter Betrag passt nicht zum aktuellen Preis |
| `FieldChanged` | Ein Feld wurde inzwischen auf dem Server geändert (Vergleich mit `old`) — nichts wird übernommen |
| `CapacityExceeded` | Neuanmeldung, Ticketart inzwischen voll |
| `AlreadyCheckedOut`, `NotCheckedIn` | Auschecken: schon ausgecheckt (mit anderer Angabe zur Kaution) bzw. gar nicht eingecheckt |

Abgelehnt (`Rejected`) u.a.: `NoSession`, `BadSignature`, `TooOld`, `NoPermission`, `NotFound`, `BadRequest`, `ClockInFuture`.

## Konflikte lösen

- `GET …/conflicts?status=Open` → Konflikt mit Operation (Gerät, Person, Zeitpunkt, Daten) und Serverstand
- `POST …/conflicts/{id}/resolve` `{ "action": "apply" | "discard", "note": "…" }` — `apply` wendet die Operation ohne
  die Konfliktprüfung an (z.B. Überbuchung zulassen), `discard` verwirft sie.

Beim Bezahlen an der Tür und bei Neuanmeldungen mit E-Mail-Adresse verschickt der Server dieselben Mails wie die
Ticketverwaltung (Bestätigung, „Zahlung eingegangen“ ggf. mit Ticketkennung).
