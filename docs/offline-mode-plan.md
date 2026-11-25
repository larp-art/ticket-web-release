# Offline-Version — Architekturplan

Vorbereitender technischer Plan für eine installierbare Offline-Version von LarpArt.
Dieses Dokument ist die Planungsgrundlage, **noch keine Implementierung**. Getroffene
Entscheidungen sind explizit als solche markiert (mit Begründung), damit sie im Nachhinein
gezielt korrigiert werden können, ohne dass der ganze Plan neu gedacht werden muss.

Status: Entwurf, ungeprüft gegen die Zielgruppe (Orga-Team im Feld ohne/mit instabilem Internet).

---

## 1. Anforderungen (wie gestellt)

1. Installierbar auf einem oder mehreren Linux- oder Windows-Rechnern.
2. Zieht sich einen Snapshot des aktuellen Ticketkontingents und der Spielerverteilungen —
   idealerweise der gesamten Datengrundlage.
3. Der Snapshot ist 7 Tage gültig.
4. Der Nutzer kann gemäß seinen Rechten alles tun wie online, außer E-Mails verschicken.
5. Änderungen werden beim nächsten Online-Login erst nach Admin-Freigabe in die
   Produktivdatenbank übernommen.
6. Konflikte (zwei Nutzer ändern denselben Datensatz) werden im Adminpanel angezeigt.
7. Die jeweils aktuellste Änderung wird standardmäßig aktiv geschaltet.
8. Der Admin kann das revertieren und aus einer Liste (nach Nutzer, Datum, Vorher→Nachher-
   Zustand aufgeschlüsselt) einen anderen Stand auswählen und festlegen.

---

## 2. Zielarchitektur — Überblick

Die Offline-Version ist **keine separate Anwendung**, sondern ein alternativer
Deployment-Modus derselben Codebasis (`LarpArt.Api` + gebautes React-Frontend), der:

- gegen eine **lokale SQLite-Datenbank** statt der Produktions-PostgreSQL läuft,
- als **einzelne ausführbare Datei** (self-contained .NET-Publish) läuft, ohne Docker,
  IIS oder separaten Webserver — Kestrel bedient API und die gebauten Frontend-Dateien
  aus demselben Prozess,
- sich per **signiertem Offline-Token** authentifiziert statt per Login gegen den
  Produktivserver,
- Änderungen lokal sammelt und beim nächsten Online-Kontakt als **Changeset-Batch**
  hochlädt, statt sie direkt zu schreiben.

```
[Online-Produktivsystem]                    [Offline-Installation, Feld-Laptop]
   PostgreSQL                                   SQLite (aus Snapshot importiert)
   LarpArt.Api (Kestrel + Nginx)                LarpArt.Api (Kestrel, self-contained .exe)
   React-Build (Nginx statisch)                 React-Build (aus demselben Prozess serviert)
        │                                              │
        │  1. Snapshot-Export (Admin/Editor)            │
        ├──────────────────────────────────────────────►
        │     .larpart-snapshot Datei (Zip)             │
        │                                                │  (7 Tage autark nutzbar)
        │  2. Sync-Upload bei Rückkehr online             │
        ◄──────────────────────────────────────────────┤
        │     Changeset-Batch (JSON)                     │
        │                                                │
        ▼                                                
   Admin-Panel: Konflikte / Freigaben
```

**Warum kein Docker/PostgreSQL im Feld:** Zielrechner sind vermutlich private
Laptops von Orga-Mitgliedern ohne Docker-Kenntnisse. SQLite ist eine einzelne Datei,
braucht keine Installation eines Datenbank-Servers.

**Günstige Ausgangslage:** Die Codebasis nutzt bereits durchgängig `text`-Spalten mit
manueller JSON-Serialisierung in C# (`*Json`-Felder wie `PageSectionsJson`,
`CustomFieldAnswersJson` etc.) statt nativer Postgres-`jsonb`-Operatoren in LINQ-Queries.
Das senkt das Risiko einer SQLite-Portierung erheblich — die riskanten Stellen sind
eher Datumsarithmetik/Concurrency, nicht das Datenmodell selbst.

### 2.1 Ausführung — wie startet der Nutzer das Programm

Die Offline-Version ist **kein natives GUI-Programm** (kein Electron, kein WPF) — die
ausführbare Datei ist gleichzeitig der Webserver. Bedienoberfläche bleibt das bestehende
React-Frontend, aufgerufen im normalen Browser gegen `localhost`.

**Windows:**
1. Doppelklick auf `LarpArt-Offline.exe` (portable, keine Installation nötig)
2. Ein Konsolenfenster startet Kestrel auf `http://localhost:5089` (Platzhalter-Port) und
   öffnet automatisch den Standardbrowser auf dieser Adresse (analog zu Tools wie
   `dotnet watch` oder lokalen Entwicklungsservern)
3. Fenster/Prozess offen lassen, solange gearbeitet wird; Schließen des Konsolenfensters
   beendet den lokalen Server

**Linux:**
1. `./larpart-offline` im Terminal ausführen (oder Desktop-Starter, falls eingerichtet)
2. Gleiches Verhalten: lokaler Kestrel-Server, Browser manuell oder automatisch (`xdg-open`)
   auf `http://localhost:5089`

**Erststart vs. Folgestarts:**
- Erststart: Programm erkennt, dass noch keine lokale `data.db` existiert, zeigt eine
  einfache Einrichtungsseite ("Snapshot importieren") mit Dateiauswahl für die
  `.larpart-snapshot`-Datei. Entpackt `data.db`, `offline-token.jwt` und `uploads/` an
  einen festen lokalen Pfad (z. B. `%LOCALAPPDATA%\LarpArt-Offline` bzw.
  `~/.local/share/larpart-offline`).
- Folgestarts: lokale Daten sind schon vorhanden, Programm startet direkt in die normale
  Oberfläche, meldet den Nutzer über das gespeicherte Offline-Token automatisch an
  (kein Passwort-Login nötig, siehe §5) und zeigt die verbleibende Gültigkeit
  (Countdown zu den 7 Tagen) sichtbar im UI.
- Ein neuer Snapshot (z. B. weil die 7 Tage abgelaufen sind, oder um aktuelle Online-
  Daten nachzuziehen) wird über dieselbe Einrichtungsseite erneut importiert und ersetzt
  den lokalen Stand — vorausgesetzt, alle bisherigen Änderungen wurden bereits
  hochgeladen (§7), sonst Warnhinweis vor Datenverlust.

Kein Installer im klassischen Sinn nötig (keine Registry-Einträge, kein Admin-Zugriff auf
dem Feld-Laptop erforderlich) — reduziert Reibung für Orga-Mitglieder, die das Programm
kurzfristig auf einem privaten Rechner einrichten.

---

## 3. Entscheidungen (getroffen, zur Kontrolle dokumentiert)

| # | Entscheidung | Begründung |
|---|---|---|
| E1 | Lokale DB: **SQLite**, nicht eingebettetes Postgres | Zero-Install, eine Datei, von EF Core nativ unterstützt |
| E2 | Verteilung: **Self-contained .NET-Publish** (eine Datei pro OS), kein Docker | Zielgruppe hat vermutlich keine Docker-Erfahrung |
| E3 | Offline-Auth: **signiertes Offline-Token** (7 Tage gültig), kein lokales Passwort-Login | Vermeidet Passwort-Hash-Verteilung auf Feld-Laptops |
| E4 | Getrenntes **Offline-Signing-Secret** (nicht `Jwt:Secret` der Produktion) | Verlust eines Feld-Laptops darf nicht den Produktions-Signierschlüssel kompromittieren |
| E5 | Snapshot-Umfang: **alle operativ relevanten Tabellen** (siehe §4), explizit ohne `EmailOutbox`, `InvitationTokens`, Passwort-Hashes | Diese Daten sind offline weder nötig noch sinnvoll nutzbar |
| E6 | E-Mail-Versand: **vollständig deaktiviert** während offline; beim Sync-Approval wird der normale Online-E-Mail-Pfad für die übernommene Änderung reaktiviert | Erfüllt "keine E-Mails offline" wörtlich, ohne dass Teilnehmer:innen ihre Bestätigungsmails dauerhaft verlieren |
| E7 | Konfliktauflösung: **additiv, kein Merge** — pro Entität wird eine ganze Changeset-Version gewählt, nicht feldweise gemischt | Feldweises Merging ist fehleranfällig und für Admins schwer nachvollziehbar; grobkörnige Versionswahl ist verständlicher |
| E8 | Default bei Konflikt: **zeitlich neueste Änderung wird aktiv**, Admin kann jederzeit umschalten | Entspricht Anforderung 7 wörtlich |

---

## 4. Snapshot — Inhalt und Format

### 4.1 Enthaltene Daten (Entscheidung E5)

Eingeschlossen (aus `src/LarpArt.Domain/Entities/`):

- `Event`, `EventParticipantCategory`, `EventAdditionalBooking`, `EventContent`,
  `RegistrationField`
- `Registration`, `RegistrationAddon`
- `DistributionPosition`, `DistributionRoom`, `DistributionAssignment`
- `Location`, `LocationArea`, `LocationRoom`, `LocationLink` (Dokumente nur als Metadaten,
  siehe §4.3)
- `CharacterApplication`, `CharacterTypeOption`
- `User` + Rollen + `RoleConfig` + `TicketTypePermission` (für lokale Rechteprüfung)
- `SiteSettings` (Branding/Verhalten konsistent zur Produktion)

Ausgeschlossen:

- `EmailOutbox` (transaktional, im Offline-Kontext bedeutungslos)
- `InvitationToken` (sicherheitskritisch, kurzlebig)
- Passwort-Hashes (Offline-Auth läuft über Token, nicht Passwort — siehe §5)
- `Order`/`Ticket`/`TicketApplication` (Legacy-Kaufabwicklung, nicht Kernbetrieb im Feld)
- `InfomailCategory`/`InfomailItem`/`InfomailTemplate*` (E-Mail-Design, offline irrelevant)

### 4.2 Format

Eine Datei `<event-slug>-<datum>.larpart-snapshot` (Zip-Container):

```
manifest.json        { exportedAt, expiresAt, exportedByUserId, appVersion, scopeEventIds }
data.db               vorbefüllte SQLite-Datenbank (per EF-Core-Migrationen erzeugtes Schema)
offline-token.jwt     signiertes 7-Tage-Token (siehe §5)
uploads/              Kopien der referenzierten Charakterbilder
```

`expiresAt = exportedAt + 7 Tage` (Anforderung 3) — wird sowohl im Manifest als auch als
`exp`-Claim im Token geführt, damit die Gültigkeit nicht allein clientseitig durchsetzbar ist.

### 4.3 Neuer Export-Endpunkt

```
GET /api/admin/offline/snapshot?eventId={id}
Autorisierung: Admin, Editor
```

Serialisiert die in §4.1 gelistete Teilmenge in eine frische SQLite-Datei (per
`EFCore.Sqlite`-Provider zur Laufzeit erzeugt, nicht per manuellem SQL), verpackt sie mit
Manifest, Token und Bilddateien zu einem Zip und liefert es als Download.

Da ein Snapshot **pro Event** sinnvoller ist als global (Datengröße, Relevanz im Feld),
ist `eventId` Pflichtparameter. Mehrere Events erfordern mehrere Snapshots oder eine
spätere Erweiterung auf Mehrfachauswahl.

---

## 5. Offline-Authentifizierung

Kein lokales Login gegen die SQLite-Kopie der `AspNetUsers`-Tabelle. Stattdessen:

1. Beim Snapshot-Export erzeugt der Server ein JWT mit denselben Claims wie eine normale
   Session (`sub`, Rollen), zusätzlich `offline: true` und `snapshotId`, signiert mit dem
   **separaten Offline-Secret** (E4), `exp` = Exportzeitpunkt + 7 Tage.
2. Die Offline-Installation validiert dieses Token lokal (kennt nur das Offline-Secret,
   nicht `Jwt:Secret` der Produktion) und leitet daraus die Berechtigungen exakt über das
   bestehende `IPermissionService`/`RoleConfig`-System ab — **keine Neuimplementierung der
   Rechtelogik**, nur eine andere Token-Quelle.
3. Nach Ablauf der 7 Tage verweigert die Offline-Instanz weitere Schreibaktionen
   (Lesen bleibt möglich, mit deutlichem Hinweis-Banner).

Mehrere Rechner (Anforderung 1, "einem oder mehreren") bedeuten mehrere unabhängige
Snapshots mit je eigenem Offline-Token — jede Installation arbeitet auf ihrer eigenen
SQLite-Kopie, daher die Notwendigkeit der Konflikterkennung beim Zusammenführen.

---

## 6. E-Mail-Verhalten offline (Entscheidung E6)

Neue Implementierung `OfflineEmailOutboxService : IEmailOutboxService`, die beim Start im
Offline-Modus statt der echten (`src/LarpArt.Infrastructure/Services/EmailOutboxService`
o.ä.) registriert wird:

- `QueueAsync(...)` schreibt **nichts**, sendet **nichts** — reiner No-Op.
- Der auslösende Fachvorgang (z. B. Statuswechsel auf "Bestätigt") wird trotzdem ganz normal
  als Changeset erfasst.
- Bei Admin-Freigabe des Changesets nach Sync läuft der **normale Online-Pfad** einmalig an
  (derselbe Code, der auch bei einer Live-Statusänderung die Bestätigungsmail auslöst) —
  Teilnehmer:innen bekommen ihre Mail also mit Verzögerung, aber nicht gar nicht.

---

## 7. Sync-Rückspielung — Datenmodell

Zwei neue Entitäten in `src/LarpArt.Domain/Entities/`:

```csharp
public class SyncChangeset
{
    public Guid Id { get; set; }
    public Guid SnapshotId { get; set; }
    public Guid UserId { get; set; }
    public string EntityType { get; set; }      // z.B. "Registration"
    public Guid EntityId { get; set; }
    public string ChangeType { get; set; }       // Create | Update | Delete
    public string BeforeJson { get; set; }        // Zustand im Snapshot zum Exportzeitpunkt
    public string AfterJson { get; set; }          // Zustand nach Offline-Bearbeitung
    public DateTime ClientTimestamp { get; set; }  // wann offline geändert
    public DateTime UploadedAt { get; set; }
    public string Status { get; set; }             // Pending | Approved | Rejected | Superseded
}

public class SyncConflict
{
    public Guid Id { get; set; }
    public string EntityType { get; set; }
    public Guid EntityId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public Guid? ActiveChangesetId { get; set; }    // aktuell gültige Version
    // Navigation: alle konkurrierenden SyncChangeset-Einträge zu (EntityType, EntityId)
}
```

**Konflikterkennung:** Jede Entität im Snapshot führt einen Zeitstempel
(`LastModifiedAt`, neu, siehe §9 Voraussetzung) mit dem Stand zum Exportzeitpunkt. Beim
Sync-Upload vergleicht der Server diesen mit dem `LastModifiedAt` des **aktuellen** Live-
Datensatzes:

- unverändert seit Export → **kein Konflikt**, Changeset kann direkt zur Freigabe vorgelegt werden
- verändert seit Export (durch Online-Nutzung oder einen bereits verarbeiteten anderen
  Sync) → **Konflikt**, `SyncConflict`-Eintrag wird erzeugt oder um das neue Changeset
  ergänzt

**Default-Auflösung (E8):** Unter allen `SyncChangeset`-Einträgen eines Konflikts wird der
mit dem spätesten `ClientTimestamp` automatisch als `ActiveChangesetId` gesetzt — der
Konflikt bleibt trotzdem sichtbar im Adminpanel (Anforderung 6 verlangt Anzeige
unabhängig von der automatischen Auflösung).

### Neue Endpunkte

```
POST /api/admin/offline/sync
  Body: SyncChangeset[]   — Upload eines Changeset-Batches einer Offline-Installation
  → legt Changesets an, erkennt Konflikte, wendet konfliktfreie Changesets NICHT automatisch an
    (Anforderung 5: alles braucht Freigabe, auch ohne Konflikt)

GET  /api/admin/sync/pending          — Liste ausstehender, konfliktfreier Changesets
GET  /api/admin/sync/conflicts        — Liste offener Konflikte mit allen Versionen
POST /api/admin/sync/{id}/approve     — Changeset auf Live-Daten anwenden
POST /api/admin/sync/{id}/reject      — Changeset verwerfen
POST /api/admin/sync/conflicts/{id}/resolve
  Body: { changesetId }               — expliziten Stand als aktiv festlegen (Anforderung 8)
```

### Anwenden eines freigegebenen Changesets

**Kein blindes Überschreiben der Zeilen.** Für jeden `EntityType` gibt es eine dedizierte
"Apply"-Routine, die denselben Domänen-/Validierungspfad durchläuft wie eine normale
Online-Änderung. Reines Feld-für-Feld-Kopieren von `AfterJson` auf die Zeile würde
Geschäftsregeln umgehen. Der Aufwand ist zwischen den Entitäten sehr unterschiedlich:

| Entität | Aufwand | Warum |
|---|---|---|
| `Registration` | **Hoch** | Kapazitäts-/Wartelisten-Neuprüfung gegen den *aktuellen* Live-Stand (nicht den Stand im Snapshot); Statuswechsel lösen E-Mails aus und laufen über `HasTicketPermissionAsync`; Ticketnummer-Vergabe ist sequenziell und pro Event — mehrere offline neu angelegte Registrierungen aus verschiedenen Snapshots können bei der Nummernvergabe kollidieren; **Neuanlage** derselben Person durch zwei Offline-Installationen ist ein Konflikttyp, den das LastModifiedAt-Modell in §7 nicht abdeckt (es gibt ja noch keine gemeinsame Zeile zum Vergleichen) |
| `RegistrationAddon` (Zusatzbuchung) | **Hoch** | Kapazität/Warteliste muss zum Apply-Zeitpunkt neu geprüft werden — zwischen Snapshot-Export und Sync können andere (online oder aus einem anderen bereits verarbeiteten Sync) dasselbe Kontingent belegt haben |
| `CharacterApplication` | **Hoch** | Gleiche Problemklasse wie `Registration`: Statusentscheidung löst E-Mail aus, Berechtigung läuft über `HasTicketPermissionAsync(ManageApplications)` |
| `DistributionAssignment` | **Hoch, andere Konfliktart** | Zwei Offline-Nutzer können *unterschiedliche* Spieler demselben Zimmer/Slot zuweisen — das ist kein Zeilenkonflikt (zwei Changesets auf dieselbe Entity-ID), sondern eine **Ressourcenkollision** zwischen zwei an sich unabhängigen Changesets. Das generische LastModifiedAt-Modell aus §7 erkennt das nicht automatisch — braucht eine zusätzliche, entitätsspezifische Prüfung ("ist der Slot inzwischen belegt?") |
| `Event` / `EventParticipantCategory` (Kontingentgrößen) | **Mittel** | Wenn offline sowohl die Kategorie-Kapazität als auch neue Registrierungen dazu geändert wurden (ggf. aus verschiedenen Snapshots), hängt das Ergebnis von der **Reihenfolge** ab, in der Changesets angewendet werden — muss definiert werden (Vorschlag: erst strukturelle Änderungen wie Kapazitäten, danach Registrierungen) |
| `DistributionRoom` / `DistributionPosition` (Struktur) | **Mittel** | Löschen/Verkleinern eines Raums offline, während online oder in einem anderen Sync neue Zuweisungen dazu gemacht wurden, kann verwaiste `DistributionAssignment`-Einträge erzeugen |
| `RegistrationField` (eigene Formularfelder) | **Mittel** | Antworten liegen als `CustomFieldAnswersJson` nach Feld-ID codiert vor — wird das Feld online gelöscht/umbenannt während offline noch Antworten dazu gesammelt werden, entsteht eine referenzielle Lücke ohne Fehlermeldung |
| `Location`, `CharacterTypeOption`, `SiteSettings`, `LocationLink` | **Niedrig** | Flache Konfigurationsdaten ohne Nebenwirkungen oder Kapazitätslogik — nahezu direktes Anwenden möglich |

**Konsequenz für den Phasenplan:** Phase 4 ("Konflikterkennung + Admin-Oberfläche") sollte
in zwei Schritte geteilt werden — zuerst das generische Zeilen-Konfliktmodell (deckt die
Hälfte der Fälle), danach die entitätsspezifischen Erweiterungen für
`DistributionAssignment` (Ressourcenkollision) und `Registration`-Neuanlage
(Duplikaterkennung ohne gemeinsame Basiszeile). Diese beiden sind vermutlich der
eigentliche Zeitaufwand von Phase 4, nicht die Admin-UI selbst.

---

## 8. Admin-Oberfläche

Neue Seite `frontend/src/pages/admin/SyncAdminPage.tsx`, verlinkt vom Dashboard:

- **Ausstehend**: konfliktfreie Changesets, einzeln oder gesammelt freigebbar
- **Konflikte**: pro Entität eine Liste aller konkurrierenden Changesets, aufgeschlüsselt
  nach **Nutzer, Datum, Vorher→Nachher** (Anforderung 8 wörtlich), mit Radio-Auswahl,
  welche Version aktiv sein soll (vorbelegt mit der zeitlich neuesten, E8)
- **Verlauf**: vollständige Versionshistorie einer Entität, auch über den unmittelbaren
  Konflikt hinaus, damit ein Admin auf einen beliebigen früheren Stand zurück kann
  ("revertieren")

---

## 9. Voraussetzung: Concurrency-Tracking

Für die Konflikterkennung (§7) braucht jede synchronisationsfähige Entität ein
`LastModifiedAt` (oder EF-Core-`[Timestamp]`-`RowVersion`). Aktuell führen nur einzelne
Entitäten einen Zeitstempel (`Registration.CreatedAt` existiert, aber kein
"zuletzt geändert"). Das ist die einzige Änderung an der **Produktionsdatenbank**, die
schon vor der eigentlichen Offline-Funktion sinnvoll separat umsetzbar ist — unabhängig
nützlich (z. B. für Audit-Zwecke), geringes Risiko, eigene Migration.

---

## 10. Phasenplan

| Phase | Inhalt | Abhängigkeit |
|---|---|---|
| 0 | `LastModifiedAt`-Tracking auf sync-relevanten Entitäten (§9) | — |
| 1 | SQLite-Provider-Umschaltung, self-contained Publish-Profil, Snapshot-Export (nur lesen, kein Sync zurück) | Phase 0 |
| 2 | Offline-Token-Auth (E3–E4), volle Offline-Bearbeitung inkl. E-Mail-Stummschaltung (§6) | Phase 1 |
| 3 | `SyncChangeset`-Upload, konfliktfreie Freigabe (§7, ohne Konflikte) | Phase 2 |
| 4 | Konflikterkennung + Admin-Oberfläche (§7–§8 vollständig) | Phase 3 |
| 5 | Installer/Doku für Windows + Linux, Feldtest mit echten Nutzer:innen | Phase 4 |

Jede Phase ist für sich funktionsfähig testbar, keine Phase erfordert Vorgriff auf eine
spätere. Empfehlung: nach Phase 1 einen Realitätscheck einbauen (funktioniert SQLite mit
den bestehenden EF-Core-Queries reibungslos, oder gibt es Übersetzungsprobleme?), bevor in
Phase 2–4 investiert wird.

---

## 11. Offene Risiken

- **SQLite-Kompatibilität ungetestet.** Einzelne LINQ-Queries könnten Postgres-spezifisches
  Verhalten voraussetzen (z. B. Sortierung von `NULL`-Werten, Datumsvergleiche). Erst in
  Phase 1 verifizierbar.
- **"Apply"-Routinen pro Entität** (§7, Tabelle) sind der eigentliche Aufwandstreiber,
  nicht das Sync-Protokoll selbst. `DistributionAssignment` und `Registration`-Neuanlagen
  brauchen zusätzlich zum generischen Zeilenkonflikt-Modell eigene Konflikterkennung
  (Ressourcenkollision bzw. Duplikaterkennung ohne gemeinsame Basiszeile).
- **Bilddateien im Snapshot** können den Download groß machen (Charakterbilder). Ggf.
  Komprimierung oder Verzicht auf ältere/inaktive Registrierungen im Snapshot-Scope nötig.
- **Offline-Secret-Rotation**: Wird ein Feld-Laptop kompromittiert, muss das Offline-Secret
  rotierbar sein, ohne die Produktion zu beeinträchtigen (E4 trennt sie bereits, aber die
  Rotation selbst ist noch nicht geplant).
