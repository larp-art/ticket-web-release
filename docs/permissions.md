# Berechtigungen — Rollen, Modul-Rechte, Policies

Technische Beschreibung des Berechtigungssystems (Nutzersicht: Abschnitt "Berechtigungssystem"
in der README). Gilt identisch für `larp-art-web` und `larp-art-tickets`.

## Bausteine

| Baustein | Ort | Zweck |
|---|---|---|
| Identity-Rollen | `AspNetRoles`, angelegt von `SeedRolesAsync` (`Program.cs`) bei jedem Start (idempotent) | Die eigentlichen Rollen, die Nutzern zugewiesen werden |
| `RoleConfig` | Tabelle `RoleConfigs`, Entity `Domain/Entities/RoleConfig.cs` | Pro Rolle die globalen Haken der Rollen-Matrix (Einstellungen → Rollen) |
| `TicketTypePermission` | Tabelle `TicketTypePermissions` | Pro Ticketkategorie und Rolle feinere Rechte (Sehen/Bestätigen/Bewerbungen/Bezahlt/Stornieren/Alles) |
| `IPermissionService` | `Application/IPermissionService.cs`, Implementierung `Infrastructure/Services/PermissionService.cs` | `HasTicketPermissionAsync` (pro Kategorie), `HasModuleAsync` (Modul-Rechte), `GetPermissionsAsync` (alles auf einmal, `GET /api/permissions`) |
| `ModulePermissionRequirement` / `-Handler` | `Api/Authorization/` | Verbindet ASP.NET-Authorization-Policies mit den Modul-Rechten aus `RoleConfig` |

`Admin` ist überall ein unbedingter Bypass (`IsAdmin` bzw. `IsInRole("Admin")`) — unabhängig von jeder Matrix.

## Zwei Ebenen der Absicherung

**1. Modul-Rechte über Policies** (Events, Seiten, Zahlungsempfänger, Locations, Spielerverteilung):
Der Endpunkt trägt `[Authorize(Policy = "...")]`. Der `ModulePermissionHandler` lässt durch, wenn

- der Nutzer `Admin` ist, **oder**
- der Nutzer eine der fest hinterlegten *Fallback-Rollen* der Policy hat (bewahrt das bisherige
  Verhalten der eingebauten Rollen), **oder**
- eine seiner Rollen in `RoleConfig` den passenden Haken gesetzt hat (`HasModuleAsync`).

Registriert in `Program.cs` (`AddAuthorization`):

| Policy | `ModulePermission` / `RoleConfig`-Spalte | Fallback-Rollen | Schützt |
|---|---|---|---|
| `EditEvents` | `Events` / `CanEditEvents` | Editor | Anlegen, Bearbeiten, Duplizieren von Veranstaltungen inkl. Inhalte, Einladungen, Anmeldeformularfelder (`EventsController`) |
| `EditPages` | `Pages` / `CanEditPages` | Editor | Admin-Liste, Anlegen, Bearbeiten, Sortieren von CMS-Seiten (`PagesController`) |
| `EditPaymentRecipients` | `PaymentRecipients` / `CanEditPaymentRecipients` | — | Gesamter `PaymentRecipientsController` (Kontodaten) |
| `EditLocations` | `Locations` / `CanEditLocations` | Editor, EventManager | Gesamter `LocationsController` (außer den anonymen Share-/Import-Endpunkten) |
| `ManageDistribution` | `Distribution` / `CanManageDistribution` | Editor, Registrar, EventManager | Gesamter `PlayerDistributionController` |
| `Orga` | `Orga` / `CanAccessOrga` | — (nur Admin + per Matrix freigegebene Rollen) | Gesamter `OrgaController` (Orga-Bereich `/orga`: Themenbereiche, Items, interne Ablage). Das Frontend prüft den Zugang über `GET /api/permissions` (`canAccessOrga`), nicht über `ADMIN_ROLES` — `/orga` liegt bewusst außerhalb von `/admin`, damit auch eigene Rollen ohne Admin-Zugang (z.B. "Plot-Team") hineinkommen. Themenbereiche löschen: Admin oder Ersteller |
| `OrgaFinance` | `OrgaFinance` / `CanManageOrgaFinance` | — | Gesamter `OrgaFinanceController` sowie im `OrgaController` alle Themenbereiche der Art `finance` und deren Dokumente (ohne das Recht: auf dem Dashboard ausgeblendet, sonst 403). Unabhängig von `CanAccessOrga` vergeben — wer Finanzen pflegen soll, braucht in der Regel beide Haken |
| `CheckInApp` | `CheckInApp` / `CanUseCheckInApp` | — (CheckIn/Registrar/Ticketverwaltung per Migration bzw. `SeedRolesAsync` vorbelegt, in der Matrix entziehbar) | Check-In-API v2 (`/api/checkin/v2`, Check-In-App): Geräte einrichten, Snapshot, Arbeitsstapel. Welche Tickets jemand dort einchecken darf, entscheidet `TicketAction.CheckIn`: `CanCheckInAll` in der Rollen-Matrix oder `CanCheckIn` je Ticketart (`TicketTypePermission`, die „Stapel“ der App) |
| `CheckInConflicts` | `CheckInConflicts` / `CanResolveCheckInConflicts` | — (Registrar/Ticketverwaltung vorbelegt) | Zurückgehaltene Offline-Änderungen der Check-In-App prüfen und auflösen |
| — (keine Policy) | `CheckInDevice` / `CanManageCheckInDevice` | — (`CheckInKeyUser` per `SeedRolesAsync` vorbelegt) | Check-In-Key-User: Geräte sperren (`CheckInSyncService`); in der App Kiosk-Modus schalten, Kiosk beenden, Gerät zurücksetzen — das prüft die App anhand von `canManageCheckInDevice` aus `GET /api/permissions`. Matrix-Spalte „Check-In-Key-User“ |

**Löschen bleibt bewusst Admin-exklusiv** (`[Authorize(Roles = "Admin")]` auf den jeweiligen
`Delete`-Aktionen) und ist nicht Teil dieser Policies. Ebenso behalten `DELETE positions/{id}` und
`DELETE rooms/{id}` in der Spielerverteilung ihre eigene feste Rollenliste (Admin, Editor,
EventManager).

Vorgeschichte: Bis 2026-09-20 hatten `CanManageDistribution` und `CanEditLocations` trotz Checkbox
in der Rollen-Matrix **keine Wirkung** — die Controller prüften nur feste Rollennamen. Seitdem
laufen alle fünf Modul-Rechte über dieselben Policies.

**2. Ticket-Domäne: grobe Tür + feine Prüfung.** Registrierungen, Bewerbungen, Bestellungen,
Dashboard, Infomail-Vorschau, E-Mail-Outbox und Ticket-Verwaltung sind weiterhin über **feste
Rollenlisten** in `[Authorize(Roles = "...")]` abgesichert (die "Tür"). Innerhalb der Aktionen
entscheidet `HasTicketPermissionAsync` pro Ticketkategorie feiner (globale Haken
`CanViewAll`/`CanManageAllRegistrations`/`CanManageAllApplications`/`CanManageAllPayments` aus
`RoleConfig` + kategoriespezifische `TicketTypePermission`).

> **Merke:** Eine neue Rolle in dieser Domäne braucht **beides** — passende Haken in `RoleConfig`
> *und* einen Eintrag in den festen Rollenlisten. Fehlt der Listeneintrag, kommt die Rolle trotz
> gesetzter Haken nie an der Tür vorbei. Beim Anlegen von `Ticketverwaltung` wurde sie deshalb in
> alle Listen aufgenommen, in denen Registrar/Kassenwart/Observer stehen (Ausnahme: `CheckIn`,
> das eine eigene, unabhängige Rolle bleibt).

**DSGVO-Auskunft** (`GET /api/events/{slug}/registrations/{id}/data-export`, Knopf im Ticket-Detail
der Ticketverwaltung): Tür `Admin,Registrar,Ticketverwaltung`, dazu `CanManageAllRegistrations`
(„Bestätigen & Stornieren“ für alle) oder Admin. Bewusst kein Recht je Ticketart: Der Export umfasst
alle Veranstaltungen und ein Benutzerkonto mit derselben Adresse. Jeder Export wird geloggt (wer,
wann, welche Adresse). Die Selbstauskunft auf „Meine Buchung“ braucht kein Recht, sie geht als
einmaliger Link an die Adresse des Tickets.

## Eingebaute Rollen

Angelegt von `SeedRolesAsync` (Rolle) und per Migration (vorbelegte `RoleConfig`-Haken mit festen
GUIDs `10000000-0000-0000-0000-00000000000N`):

| Rolle | Vorbelegte Haken (Matrix) | Zusätzlich fest verdrahtet |
|---|---|---|
| `Admin` | alle | Bypass überall |
| `Ticketverwaltung` | Alle Anmeldungen sehen, Bestätigen & Stornieren (alle Typen), Bewerbungen verwalten (alle Typen), Bezahlt markieren (alle Typen) | in allen Ticket-Domänen-Rollenlisten (siehe oben); bewusst **kein** Veranstaltungen-bearbeiten |
| `Registrar` | Alle sehen, Bestätigen & Stornieren, Bewerbungen | Registrierungs-/Bewerbungs-Endpunkte |
| `Kassenwart` | Alle sehen, Bezahlt markieren | Zahlungs-/Bestell-Endpunkte |
| `Observer` | Alle sehen | rein lesend |
| `Editor` | Alle sehen, Locations bearbeiten | Policy-Fallback für Events, Seiten, Locations, Spielerverteilung |
| `EventManager` | Alle sehen, Spielerverteilung, Locations bearbeiten | Policy-Fallback für Locations, Spielerverteilung |
| `CheckIn` | Check-In-App, alle Ticketarten einchecken | nur Check-In-Endpunkte |
| `CheckInKeyUser` | Check-In-App, alle Ticketarten einchecken, Check-In-Key-User (Rolle und Haken legt `SeedRolesAsync` an, nicht die Migration) | wie `CheckIn` nur in der App; für den Web-Check-In zusätzlich die Rolle `CheckIn` vergeben |

`Bewerbungsmanager` wurde nie als Identity-Rolle angelegt (toter `RoleConfig`-Datensatz, entfernt
in `RemoveOrphanedBewerbungsmanagerRole`), `Accountant` wurde durch `Kassenwart` ersetzt. Das
frühere `Editor`-Standardrecht "Seiten und Inhalte verwalten" gilt weiter über den Policy-Fallback.

## Ein neues Modul-Recht hinzufügen (Checkliste)

1. `RoleConfig` um `bool CanXyz` erweitern → EF-Migration (`dotnet ef migrations add ...`,
   Default `false`, kein Recht wird automatisch vergeben).
2. `ModulePermission`-Enum (`IPermissionService.cs`) um `Xyz` ergänzen.
3. `PermissionService`: Fall in `HasModuleAsync` **und** in `GetPermissionsAsync` (alle drei
   Rückgabepfade: Admin, ohne Rollen, mit Rollen) + `UserPermissionsDto` erweitern.
4. `RolesController`: Feld in `GetAll`-Projektion, `UpdateRoleRequest` und `Update`.
5. Policy in `Program.cs` registrieren (Fallback-Rollen = wer es bisher hart verdrahtet durfte).
6. Am Endpunkt `[Authorize(Roles = ...)]` gegen `[Authorize(Policy = "...")]` tauschen.
7. Frontend: `RolesAdminPage.tsx` (Interface `RoleConfig` + Eintrag in `MODULE_FLAGS`) und die
   Labels `admin.roles.flags.*` in `de.json`/`en.json`.

## Neue eingebaute Rolle hinzufügen

1. Name in `SeedRolesAsync` (`Program.cs`) ergänzen.
2. Migration mit `INSERT INTO "RoleConfigs" ...` (nächste freie GUID, `IsBuiltIn = true`, gewünschte
   Haken) und passendem `DELETE` im `Down()` — Muster: `AddPermissionSystem`,
   `AddTicketverwaltungRole`. Die Migration ändert kein Schema, `ModelSnapshot` bleibt unberührt.
3. Rolle in die passenden **festen Rollenlisten** der Ticket-Domäne aufnehmen (siehe oben) und ggf.
   in die Policy-Fallbacks.

## Zahlungsempfänger-Auflösung (verwandtes Thema)

Für Zahlungsaufforderungs-Mails (`PaymentRecipientService.BuildPaymentRequestDataAsync`), jeweils
nur falls gesetzt, sonst gilt die vorherige Stufe weiter:

1. globaler Standard-Empfänger (`SiteSettings.DefaultPaymentRecipientId`)
2. `Event.PaymentRecipientId` — der Empfänger der ganzen Veranstaltung (Kachel "Zahlungsempfänger"
   in der Veranstaltungskonfiguration)
3. `EventParticipantCategory.PaymentRecipientId` — nur wenn im Event das Modul "Verschiedene
   Zahlungsempfänger pro Kategorie" aktiviert ist

Ohne gespeicherte **Text-Vorlage** (Betreff/Text/Frist/Fußzeile, `SiteSettings.PaymentRequestTemplateJson`)
wird gar nichts verschickt — unabhängig davon, ob Empfänger existieren ("Kein Zahlungstemplate mit
IBAN konfiguriert"). Das Formular zeigt Standardtexte vor, auch wenn nie gespeichert wurde; der
Speichern-Button im Abschnitt "Inhalt + Vorschau" muss einmal gedrückt werden.
