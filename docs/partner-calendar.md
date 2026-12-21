# Partner-Kalender: Push und LDX-Abbildung

Events mit dem Haken **„Im Partner-Kalender zeigen“** meldet die Instanz an die eingetragenen Partner-Kalender (bisher: Kalender
der Hexer-Charta). Einrichtung unter **Konfiguration → Events → Partner-Kalender**. Code: `PartnerCalendarSync` (Auswahl,
Senden, Wiederholen) und `LdxEvents` (Abbildung auf LDX), beide in `src/LarpArt.Api/Services/`.

## Aufruf

```
POST <Partner>/api/hexer-charta/calendar/push
X-Charta-Key: hck_…

{ "replaceAll": true,
  "events": [ { "externalId": "<guid>", "title": "…", "subtitle": "…", "shortDescription": "…",
                "registrationUrl": "https://<instanz>/events/<slug>", "startDate": "2027-05-14", "endDate": "2027-05-16",
                "isCharta": true } ],
  "ldx": { "format": "ldx", "version": "0.1", "generator": "larp-art-web",
           "events": [ { "id": "https://<instanz>/e/<guid>", "status": "published", "title": "…", … } ] } }
```

Jeder Aufruf trägt die vollständige Liste zweimal: in den bisherigen Feldern (`events`) und daneben als LDX-Dokument (`ldx`).
Was nicht mehr in der Liste steht, entfernt der Partner (`replaceAll`).

**Verträglichkeit:**

- Hexer-Charta 1.2.0 bis 1.4.x liest nur `replaceAll` und `events` und überliest `ldx`. Für sie ändert sich nichts; die
  bisherigen Felder sind Zeichen für Zeichen dieselben wie vorher.
- Hexer-Charta ab 1.5.0 erkennt den Teil `ldx` an der Formatkennung und nimmt ihn. Versteht sie die Version nicht, nimmt sie
  die bisherigen Felder.
- Wird ein Aufruf mit LDX-Teil größer als 900 kB (der Empfänger nimmt 1 MB an), geht er ohne LDX-Teil raus; im Log steht eine
  Warnung. Das betrifft erst mehrere hundert Events mit langen Texten.
- Abschalten: `PartnerCalendars:Ldx=false`, als Umgebungsvariable des API-Containers `PartnerCalendars__Ldx=false` (in der
  Compose-Datei der Instanz unter `environment` eintragen, die mitgelieferte Datei reicht sie nicht durch). Dann gehen nur
  die bisherigen Felder raus.

## LDX-Abbildung

**Stand:** Der Text von LDX 0.1 lag beim Bau nicht vor. Die Namen stammen aus drei Quellen, die Spalte „Herkunft“ nennt sie:

- **Abstimmung** = Abstimmungsseite zum gemeinsamen Event-Modell mit den Feld-Codes, Stand 14.12.2026
- **Almanach** = Feldliste des LARP Almanach, Stand 02.11.2026 (eine der Vorlagen für LDX)
- **Annahme** = eigene Annahme, in keiner Unterlage belegt

Liegt der Text vor, wird nur `LdxEvents` angepasst (im Empfänger `CalendarPushReader` des Hexer-Charta-Addons) und diese Tabelle.

| LDX | Quelle in der Instanz | Herkunft |
| --- | --- | --- |
| Dokument `format` = `ldx`, `version` = `0.1`, `generator`, `events` | fest | Annahme |
| `id` | `https://<instanz>/e/<Event.Id>` (GUID statt Slug, der Slug ist änderbar) | Abstimmung (IDs als https-Adresse) |
| `status` | immer `published` | Almanach (Werte `published`, `cancelled`, `withdrawn`, `deleted`) |
| `title` | `Title` | Almanach |
| `summary.de`, `summary.en` | `Subtitle`, `SubtitleEn`, nur die vorhandenen | Abstimmung (`summary`), Form je Sprache: Almanach |
| `description.de`, `description.en` | `Description`, `DescriptionEn` als reiner Text, auf 600 Zeichen gekürzt | Almanach; die Kürzung ist eine Annahme (es gibt keine Freigabe für den vollen Text) |
| `playStart` | `StartDate`: ohne Uhrzeit `JJJJ-MM-TT`, mit Uhrzeit Ortszeit mit Abstand zu UTC (`2027-05-14T16:00:00+02:00`) | Abstimmung |
| `playEnd` | `EndDate`, gleiche Form; liegt es vor dem Beginn, der Beginn | Abstimmung |
| `url`, `registrationUrl` | `https://<instanz>/events/<Slug>` (Anmeldung ist auf der Eventseite) | Almanach |
| `correctionUrl` | `https://<instanz>/admin/events/<Event.Id>` (Editor; eine Fehlermeldung durch Besucher gibt es nicht) | Abstimmung |
| `invitationOnly` | `IsInvitationOnly` | Abstimmung |
| `minAge` | `MinAge`, wenn der Bereich Mindestalter an ist | Almanach |
| `orgaName` | Name der Seite (`SiteSettings.SiteName`), sonst der Host | Almanach |
| `orgaWebsite` | Adresse der Instanz | Almanach |
| `location.id` | `https://<instanz>/l/<Location.Id>` (wie beim Location-Hub) | Abstimmung (IDs als https-Adresse) |
| `location.name` | `Location.Name` | Almanach (dort `location` als Text); Ort als Objekt: Annahme |
| `location.locationType` | `Location.Types` als Liste: `castle`, `hostel`, `campsite`, `cabin_village`, `other` | Name: Abstimmung (`Location.locationType`), Schlüssel und Liste: Annahme (vorläufig wie beim Location-Hub) |
| `location.address.text` | `Location.Address`, unverändert | Name: Abstimmung (`address.text`); am Ort statt am Event: Annahme |
| `location.lat`, `location.lng` | `Location.Latitude/Longitude`, sonst aus dem Google-Maps-Link | Almanach (dort am Event); am Ort: Annahme |
| `capacity[].name`, `capacity[].state` | Je Ticketart der Zustand der Plätze, nie Zahlen: `open` (Platz frei oder keine Grenze), `waitlist` (voll, Warteliste an), `full`. Gezählt wie auf der Eventseite. Fehlt ohne Ticketarten und bei Bewerbungsveranstaltungen. | `capacity[].state`: Abstimmung; `name` und die Werte: Annahme (Werte wie `registrationStatus` im Almanach-Stand) |
| `lowestPrice.amount`, `lowestPrice.currency` | Günstigster heute gültiger Preis (Preisstufen) der Ticketarten, die nicht voll sind, in `EUR`. Das kann auch ein NSC-Ticket sein. Fehlt, wenn alle voll sind oder keine einen Preis hat. | Almanach |
| `ext.hexerCharta.isCharta` | `PartnerCalendarCharta` (Haken „Charta-Termin“) | Annahme (`ext.<werkzeug>` für tooleigene Angaben, wie `ext.hub.areas`) |
| `ext.hexerCharta.externalId` | `Event.Id`, die Kennung aus den bisherigen Feldern: Der Termin bleibt bei der Charta derselbe, auch „ausgeblendet“ | Annahme |

Die Angaben unter `ext.hexerCharta` setzt `PartnerCalendarSync`, nicht `LdxEvents`: Sie gelten nur für diesen Empfänger.

Plätze und Preis lösen keinen Push je Buchung aus: Der Zustand wechselt nur, wenn der letzte Platz einer Ticketart vergeben
oder wieder frei wird, und ein Push geht nur bei geändertem Inhalt raus. Der Preis ändert sich mit dem Wechsel der Preisstufe
und wenn die günstigste Ticketart voll wird.

Nicht geliefert wird `startPrecision`: Das Feld steht in LDX für „nur Monat bekannt“ und wurde in der Abstimmung weggelassen.
Ob ein Termin eine Uhrzeit hat, zeigt die Form von `playStart` (Datum oder Datum mit Uhrzeit).

Am Event heißt `format` in LDX die Art der Veranstaltung (`con`, `tavern` …). Die Formatkennung `format` = `ldx` steht nur am
Dokument, nicht am Event.

## Was für LDX fehlt

Nicht geliefert, weil die Instanz die Angabe nicht hat:

- `updatedAt` (in LDX Pflicht): Events haben keinen Änderungszeitpunkt.
- `status` `cancelled`: Es gibt keine Absage als eigenes Merkmal. `withdrawn` und `deleted`: Die Instanz merkt sich nicht, was
  sie zuletzt gemeldet hat. Im Push ersetzt das die vollständige Liste (`replaceAll`); für einen Abruf-Feed bräuchte es eine
  Tabelle dafür.
- Art der Veranstaltung (`format`), Genres (`genres`), Sicherheitswerkzeuge (`safety`, `safetyNote`), Barrierefreiheit
  (`accessibility`), Content-Hinweise (`contentWarnings`), Verpflegung (`food`), Übernachtung (`sleeping`), Kinder (`children`),
  Jugendliche (`teens`, `teensAloneFrom`), Regelwerk (`ruleSystem`), Spielwelt (`setting`), Kampagne (`campaign`), Einsteigende
  (`beginners`), Sozialtickets (`socialTickets`), Spielprofil (`profile`), Getränke (`drinks`), Ernährungsformen
  (`dietsOffered`), Sanitäranlagen (`sanitary`), Haustiere (`pets`), Einschränkungen des Orts (`Location.restrictions`).
  Kataloge gibt es nur im alten Zweig `feature/partner-feed`.
- KI-Kennzeichnung für Text (`aiLabel` am Event) und Bild (`media[].aiLabel`).
- Getrennte Anreise- und Spielzeiten.

Vorhanden, aber bewusst nicht geliefert:

- Bild (`HeroImageUrl`, in LDX `media[]`): Es fehlen Zusage der Orga, Fotografie-Angabe und KI-Kennzeichen; ohne sie darf kein
  Bild an Partner.
- Englischer Titel (`TitleEn`), Zielgruppe, Unterkunft, Verpflegung und Taverne als Freitext: in LDX nicht oder nur als
  Schlüssel vorgesehen.

Die Adresse `https://<instanz>/e/<guid>` ist die Kennung des Events und leitet auf die Eventseite weiter (Seite `/e/:id`,
Abfrage `GET /api/events/by-id/<guid>`; nur veröffentlichte, nicht geheime Events). Der Slug lässt sich im Editor ändern, die
Kennung bleibt. `/l/<guid>` bei den Locations löst noch nicht auf.
