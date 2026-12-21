# Addon-Plugins — Architektur

Mechanismus, mit dem kostenpflichtige Zusatzmodule (Shop, Infomail-Designer, ...) zur
Laufzeit geladen werden, ohne Teil dieses Open-Source-Repos zu sein und ohne dass der Kern dafür
neu kompiliert werden muss. Status: Loader-Mechanismus implementiert und identisch in allen drei
Kern-Repos (base/web/tickets) vorhanden, zwei Addons tatsächlich als externe Plugins ausgelagert
(`LicenseWidget` im `licensetool`-Repo, `Shop` unter `larp-art/addons/shop` — Letzteres war vorher
der Merch-Shop-Feature-Flag im Kern-Repo). **Keine** Lizenzprüfung bisher (siehe Offene Punkte
unten).

## Grundidee

Ein Addon ist eine separat gebaute .NET-Assembly (`<Key>.Plugin.dll`), die der Kern zur Laufzeit
per Reflection aus einem Ordner lädt — analog zu `larpart-offline` (siehe
`docs/offline-checkin.md`), nur dass das Addon dort über HTTP kommuniziert und hier direkt als
Assembly in denselben Prozess geladen wird (eigene Controller, eigene DB-Tabellen, eigene DI).

```
plugins/
  Shop/
    Shop.Plugin.dll        (+ eigene Abhängigkeiten daneben)
  InfomailDesigner/
    InfomailDesigner.Plugin.dll
```

Fehlt der `plugins/`-Ordner oder eine einzelne DLL, läuft der Host unverändert als reine
Open-Source-Basisversion weiter.

## 1. Der Vertrag: `IPluginModule`

Eigenes NuGet-Package `LarpArt.PluginContracts` — das **einzige**, was ein Addon-Repo
referenzieren darf. Zieht sich nur die ASP.NET-Core-Typen über eine `FrameworkReference`, keine
weiteren Abhängigkeiten:

```csharp
public interface IPluginModule
{
    string Key { get; }              // z.B. "Shop" — muss zum Ordnernamen passen
    string DisplayName { get; }

    void ConfigureServices(IServiceCollection services, IConfiguration configuration);
    Task MigrateAsync(IServiceProvider services, CancellationToken ct = default);
}
```

Warum ein eigenes Projekt statt z. B. `LarpArt.Application`: Addons dürfen zur Kompilierzeit
**nichts** vom Kern kennen — sonst könnten sie nicht unabhängig vom Kern gebaut und versioniert
werden.

**Seit 2026-09-16 ein eigenes Repo/Package statt lokaler Kopie:** Vorher hatte jedes der drei
Kern-Repos (base/web/tickets) seine eigene, identische Kopie dieses Projekts unter
`src/LarpArt.PluginContracts`, per `ProjectReference` eingebunden. Das funktionierte nur
scheinbar — eine Addon-DLL, gegen die Kopie von *einem* Host gebaut, hätte in einem *anderen*
Host an der `IsAssignableFrom`-Prüfung im Loader scheitern können (andere Assembly-Identität
trotz identischem Quellcode, siehe Abschnitt 2). Jetzt liegt der Vertrag in einem eigenen Repo
`larp-art/plugin-contracts` und wird als NuGet-Package über eine `nuget.config` im jeweiligen
Repo referenziert:

```xml
<PackageReference Include="LarpArt.PluginContracts" Version="1.0.0" />
```

Das Package-Registry-Projekt ist **public** — reines Interface, keine schützenswerte Logik, daher
kein Token/Secret nötig, um es zu restoren (weder lokal noch im Docker-Build; wichtig, damit
Selbstbauer der offenen Basisversion nicht extra Zugangsdaten brauchen, nur um den Kern zu
kompilieren). Release/Versionierung des Packages: siehe README in `larp-art/plugin-contracts`.

## 2. Die Isolation: `AssemblyLoadContext`

`src/LarpArt.Api/Plugins/PluginAssemblyLoadContext.cs` — Standardmuster für .NET-Plugins:

```csharp
public class PluginAssemblyLoadContext(string pluginMainDllPath) : AssemblyLoadContext(isCollectible: false)
{
    private readonly AssemblyDependencyResolver _resolver = new(pluginMainDllPath);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path != null ? LoadFromAssemblyPath(path) : null;
    }
}
```

Der `AssemblyDependencyResolver` liest die `.deps.json` neben der Plugin-DLL und findet so
NuGet-Abhängigkeiten, die das Addon mitbringt (z. B. eine PDF-Bibliothek für den
Infomail-Designer), ohne den Host zu belasten.

**Wichtige Falle:** Das Addon-Projekt darf `LarpArt.PluginContracts.dll` **nicht** in sein eigenes
Output-Verzeichnis kopieren (`ExcludeAssets="runtime"` auf der Reference im Addon-`.csproj`).
Sonst lädt der Resolver eine zweite Kopie der Contracts-Assembly, und `IPluginModule` im Addon
wäre ein *anderer* Typ als `IPluginModule` im Host — die `IsAssignableFrom`-Prüfung im Loader
schlägt dann fehl, obwohl der Code auf den ersten Blick korrekt aussieht. Fehlt die Kopie, gibt
`Load()` oben `null` zurück und die Runtime fällt automatisch auf den bereits geladenen
Host-Typ zurück — das ist der gewünschte Fall.

## 3. Der Loader: scannen, laden, instanziieren

`src/LarpArt.Api/Plugins/PluginLoader.cs`:

```csharp
foreach (var pluginDir in Directory.GetDirectories(pluginsRootPath))
{
    var pluginKey = Path.GetFileName(pluginDir);
    var dllPath = Path.Combine(pluginDir, $"{pluginKey}.Plugin.dll");
    // ... try/catch pro Addon — ein kaputtes/fehlendes Addon darf den Kern nie crashen

    var context = new PluginAssemblyLoadContext(dllPath);
    var assembly = context.LoadFromAssemblyPath(dllPath);

    var moduleType = assembly.GetTypes()
        .FirstOrDefault(t => typeof(IPluginModule).IsAssignableFrom(t) && !t.IsAbstract);

    var module = (IPluginModule)Activator.CreateInstance(moduleType)!;
    loaded.Add(new LoadedPlugin(module, assembly));
}
```

## 4. Verdrahtung in `Program.cs`

Vor `builder.Build()`: Services registrieren und die Addon-Assembly als MVC-`ApplicationPart`
einhängen (dadurch werden dessen Controller automatisch mitgeroutet, ganz ohne Referenz im Host):

```csharp
var mvcBuilder = builder.Services.AddControllers()...;
var plugins = new PluginLoader(pluginsPath, logger).LoadPlugins();

foreach (var plugin in plugins)
{
    plugin.Module.ConfigureServices(builder.Services, builder.Configuration);
    mvcBuilder.PartManager.ApplicationParts.Add(new AssemblyPart(plugin.Assembly));
}
```

Nach `app.Build()`, im bestehenden Migrations-Scope:

```csharp
foreach (var plugin in plugins)
    await plugin.Module.MigrateAsync(scope.ServiceProvider);
```

Jedes Addon bringt seine eigene `DbContext`-Klasse mit eigener Migrationshistorie mit, unabhängig
vom Kern-`AppDbContext`.

## 5. Deployment

`docker-compose.yml`, Service `api`: Bind-Mount `./plugins:/app/plugins` (kein named volume, beschreibbar für die
automatische Installation, siehe Abschnitt 7) —
Addon-DLLs landen per scp/rsync in diesem Host-Ordner, ein Container-Neustart reicht, kein
Image-Rebuild. `.gitignore` verhindert, dass der Ordner je ins OSS-Repo gerät. Konfigurierbarer
Pfad über `Plugins:Path` (Default: `/app/plugins`, siehe `appsettings.json`).

## 6. Andockpunkte: Menü und Dashboard (`addon.json`)

Ein Addon meldet selbst Einträge für Menüs und Dashboards an und schlägt vor, wo sie erscheinen — der Kern
kennt dabei kein Addon beim Namen. Unter **Einstellungen → Addons** (Seite `/admin/addons`, Karte je Addon mit Beschreibung,
„Öffnen“ und „Einstellungen“) legt der Admin je Eintrag fest:

- **wo** er erscheint — beliebig viele Stellen dieses Hosts (siehe „Andockpunkte“), auch andere als der Vorschlag des Addons,
  oder keine;
- **wie** er aus Backend und Orga-Bereich öffnet — „Als eigene Seite (Backend-Menü ausgeblendet)“ oder „Unter dem
  Backend-Menü“ (Seite `/admin/addons/open/<Key>/<id>`, die Oberfläche des Addons im Rahmen unter der Admin-Leiste, mit Link
  „Ohne Backend-Menü öffnen ↗“). Ziele, die selbst Backend-Seiten sind (`/admin/…`), stehen ohnehin unter dem Menü; aus dem
  Menü der Webseite öffnet ein Eintrag immer als eigene Seite.

Jede Änderung wirkt sofort; „Vorgabe wiederherstellen“ setzt einen Eintrag auf den Vorschlag des Addons zurück.

**Die Datei:** `addon.json` liegt neben der DLL im Plugin-Ordner (`plugins/<Key>/addon.json`, im Addon-Projekt mit
`CopyToPublishDirectory`). `PluginLoader` liest sie beim Laden (`Plugins/AddonManifest.cs`, `AddonDocks.Parse`):

```json
{
  "key": "Kartenwerkstatt",
  "displayName": { "de": "Kartenwerkstatt", "en": "Map workshop" },
  "version": "1.1.0",
  "description": { "de": "…", "en": "…" },
  "icon": "🗺️",
  "app": "/api/kartenwerkstatt/app/",
  "dock": [
    { "id": "menu", "type": "menu", "slots": ["admin.settings.locations", "admin.settings"],
      "label": { "de": "Kartenwerkstatt", "en": "Map workshop" } },
    { "id": "kachel", "type": "tile", "label": "Kartenwerkstatt", "description": "Taktische Karten zeichnen", "default": true }
  ]
}
```

| Feld | Bedeutung |
|---|---|
| `key` | Optional; wenn gesetzt, muss er `IPluginModule.Key` sein — sonst wird die Datei ignoriert (ein Addon spricht nur für sich). |
| `displayName`, `description`, `icon`, `version` | Anzeige auf der Addons-Seite. Texte als `"Text"` oder `{ "de": …, "en": … }`. |
| `app` | Hauptseite des Addons (Knopf „Öffnen“, Vorgabe für `path`). |
| `dock[].id` | Eindeutig im Addon, `a-z0-9-`, höchstens 40 Zeichen. Die Admin-Einstellung hängt an `<Key>:<id>` und überlebt Updates. |
| `dock[].type` | `menu` (Menüeintrag) oder `tile` (Kachel) — wie der Eintrag gedacht ist; der Admin kann ihn trotzdem an jede Stelle setzen. |
| `dock[].slots` | Vorgeschlagene Stellen in Reihenfolge; Vorgabe ist die erste, die der Host kennt (siehe unten). Kacheln ohne Angabe: `admin.dashboard`. |
| `dock[].display` | Vorgabe fürs Öffnen aus dem Backend: `page` (eigene Seite, Standard) oder `embedded` (unter dem Backend-Menü). |
| `dock[].label`, `description`, `icon` | Beschriftung, Tooltip, Kachel-Symbol (ohne `icon`: das des Addons). |
| `dock[].path` | Ziel, nur Pfade dieser Seite (`/…`, nicht `//…`, kein Schema). `/admin/…` öffnet in der Admin-App, alles andere per Seitenwechsel. |
| `dock[].default` | Sichtbar, solange der Admin nichts anderes eingestellt hat (Standard `true`). |
| `dock[].roles` | Optional: nur für Konten mit einer dieser Rollen. Die Rechte prüft trotzdem immer die Zielseite. |

**Andockpunkte in diesem Host** (`AddonSlots.All`, auf der Addons-Seite nach Bereich gruppiert):

| Stelle | Bereich | Wo |
|---|---|---|
| `admin.nav` | Backend | oberste Leiste, nach den festen Punkten |
| `admin.settings` | Backend | Menü „Einstellungen“, nach „Seiten“ |
| `admin.settings.locations` | Backend | Unterpunkt von „Locations“ im Menü und Knopf im Kopf der Locations-Seite |
| `admin.distribution.plan` | Backend | Knopf im Zeltplatz-Zeichner eines Areals (oben rechts und bei einer gewählten Fläche), siehe unten |
| `admin.dashboard` | Backend | Kacheln auf dem Dashboard, nach den festen |
| `orga.dashboard` | Orga-Bereich | Leiste über den Themenbereichen des Orga-Dashboards |
| `site.nav` | Webseite | Hauptmenü, nur für Angemeldete, nach Dashboard/Orga |

larp-art-base hat dieselbe Mechanik mit eigenen Stellen (ohne Locations und Orga, dafür `site.account`, das Konto-Menü).
Unbekannte Stellen werden übersprungen; hat ein Host keine der vorgeschlagenen, erscheint der Eintrag zunächst nirgends, der Admin
kann ihn aber selbst an eine Stelle setzen.

**Stellen mit Zusammenhang:** `admin.distribution.plan` ist für Werkzeuge gedacht, die auf dem gezeichneten Plan eines Areals
aufbauen. Im `path` ersetzt der Zeichner `{slug}` (Veranstaltung) und `{positionId}` (Areal); über den Knopf bei einer gewählten
Fläche hängt er `?shape=<Id der Fläche>` an. Vor dem Wechsel speichert er den Plan, das Addon liest ihn über
`GET /api/events/{slug}/distribution/plans`. Der Knopf erscheint erst, wenn der Plan einen Maßstab hat, und öffnet immer als eigene
Seite. Steht derselbe Eintrag an einer anderen Stelle, bleiben die Platzhalter stehen; das Addon sollte damit umgehen.

**Rechte je Veranstaltung für Addons:** Ein Addon, das Daten einer Veranstaltung bearbeitet, soll dieselbe Regel anwenden wie der
Kern (Admin, das Recht für alle Veranstaltungen, sonst die Freigabeliste genau dieser Veranstaltung). Dafür gibt es einen Dienst mit
Schlüssel, der nur aus Typen von .NET besteht (`Plugins/PluginEventAccess.cs`, kein neuer Vertrag):

```csharp
var check = services.GetKeyedService<Func<HttpContext, string, string, Task<bool>>>("LarpArt.EventAccess");
if (check == null || !await check(HttpContext, slug, "Distribution")) return Forbid();
```

Das Recht ist ein einzelner Name aus `EventRights` (`View`, `Edit`, `Tickets`, `Applications`, `Payments`, `Distribution`,
`Infomails`, `CheckIn`, `Admin`); alles andere ergibt „nein“. Ältere Hosts und base kennen den Dienst nicht (`null`): Dort muss das
Addon selbst entscheiden, z. B. nur Admin.

**Regeln, damit sich Addons nicht in die Quere kommen:** Ein Addon kann nur Einträge **hinzufügen** — feste Menüpunkte und
Einträge anderer Addons kann es weder ersetzen noch ausblenden. Eine neue Version ersetzt ihre eigene `addon.json` (sie liegt im
Plugin-Ordner des Addons); die Wahl des Admins bleibt. Gespeichert werden nur Abweichungen von der Vorgabe
(`SiteSettings.AddonDockJson`, `{ "<Key>:<id>": { "slots": [...], "display": "page"|"embedded" } }`; ältere Werte `true|false`
gelten weiter als „an der Vorgabe-Stelle“ bzw. „nirgends“), Werte nicht mehr installierter Addons bleiben stehen.
Ungültige Einträge werden einzeln mit Warnung im Log verworfen; ein kaputtes `addon.json` legt nie das Addon lahm.

**Addons ohne `addon.json`** bekommen übergangsweise die Anzeige, die der Host vorher fest eingebaut hatte
(`AddonDocks.Legacy`): Shop als Menüpunkt in der obersten Leiste, sonst eine Dashboard-Kachel für jedes Addon mit
`AdminWidgetPath` (mit den bisherigen Symbolen und Direktlinks). Auch diese lassen sich auf der Addons-Seite frei platzieren. Sobald
ein Addon eine `addon.json` mitbringt, gilt nur noch diese — dann die Zeile in `Legacy` entfernen.

**API:** `GET /api/plugins/dock` (angemeldet: sichtbare Einträge, je Stelle einer, mit `display`), `GET /api/admin/addons`
(Admin: je Eintrag `defaultSlots`, `slots`, `defaultDisplay`, `display`, `embeddable`) und `PUT /api/admin/addons/dock` (Admin;
`{ "<Key>:<id>": { "slots"?: [...], "display"?: "…" } | null }`, fehlende Felder bleiben, `null` = Vorgabe), siehe
`AddonDockController`. Frontend: `hooks/useAddonDock.tsx` (`useAddonSlot`, `AddonDockLink`, `addonHref`),
`pages/admin/AddonEmbedPage.tsx`.

**Oberfläche im Rahmen:** Für „Unter dem Backend-Menü“ lädt der Host die Oberfläche des Addons per `<iframe>` von derselben Domain
(CSP `frame-ancestors 'self'`). Die Oberfläche liest die Anmeldung selbst aus dem `localStorage` wie bisher. Links aus ihr zurück
ins Backend (`/admin/…`) verlassen den Rahmen von selbst (`breakOutOfSelfFrame`).

**Oberfläche eines Addons:** Bevorzugt in die DLL eingebettet und von einem eigenen Controller unter `/api/<addon>/app/`
ausgeliefert (Einäugiger Bandit, Kartenwerkstatt) — dann ist das Addon nur der Plugin-Ordner: kein Container, keine nginx-Route,
keine Änderung an `docker-compose`, und es läuft in jedem Host gleich.

## 7. Automatische Installation (Addon-Pakete, seit plugin-contracts 1.5.0)

Schaltet die Lizenz ein Addon frei, installiert die Instanz es selbst. Format, Signatur und Prüfung liegen in
`LarpArt.PluginContracts.Packages`, die Anbindung in `src/LarpArt.Api/Plugins/AddonUpdates.cs`.

- **Paket** (`.lap`): Zip mit `paket.json` (alle Dateien mit SHA-256, Key, Version, Hosts, beschreibbare Ordner) und
  `paket.sig` (RSA-PSS). Gebaut und signiert in der CI des Addons mit dem Werkzeug `larp-art-addon-pack` (privater
  Paketschlüssel als GitLab-Variable `ADDON_SIGNING_KEY`), hochgeladen auf den Lizenzserver. Die Instanz glaubt nur dem
  öffentlichen Schlüssel, der fest in plugin-contracts steht; der Lizenzserver selbst kann nichts signieren.
- **Holen**: `AddonUpdateWorker` fragt zwei Minuten nach dem Start und dann alle sechs Stunden (`Addons:CheckMinutes`) den Lizenzserver
  (`POST /api/packages/available`), lädt fehlende und neuere freigeschaltete Addons, prüft Prüfsumme und Signatur und legt
  sie in `plugins/.bereit/<Key>` ab. Nur bei gültiger Lizenz und nur, wenn der Plugin-Ordner dieser Instanz gehört
  (`plugins/.instanz` mit der Domain; zwei Instanzen mit demselben Ordner würden sich sonst gegenseitig Addons einspielen).
- **Einsetzen**: nur beim Start, vor dem Loader (`AddonStartup`). Erst `pg_dump` nach `plugins/.sicherung` (die letzten drei
  bleiben), ohne gelungene Sicherung wird nichts eingesetzt. Die bisherige Version wandert nach `plugins/.vorher/<Key>`,
  beschreibbare Ordner des Addons ziehen mit. Ein Paket, das bei der erneuten Prüfung durchfällt, wird verworfen.
- **Neustart nötig** (eine Regel für Knopf, Nacht und Anzeige, `AddonUpdateService.RestartPending`): ein Paket wartet in
  `plugins/.bereit`, eine vorige Version soll zurück, **oder** die Freischaltung eines installierten Addons hat sich seit dem
  Start geändert, in beide Richtungen (`Plugins/AddonActivation.cs`). Verglichen wird mit dem Lizenzstand beim Start, nicht
  mit „geladen“: Ein Addon, das wegen eines Fehlers nicht lädt, löst keinen Neustart aus. Solange der Lizenzserver in diesem
  Lauf noch nicht geantwortet hat, zählt eine Freischaltung nicht als geändert. Mit `Addons:RequireSignature` bleiben von Hand
  installierte Addons außen vor.
- **Neustart**: nachts zur Uhrzeit `Addons:RestartTime` (Standard 03:30, `Addons:TimeZone` Europe/Berlin), wenn er nötig ist,
  oder per Knopf „Jetzt installieren/aktivieren und neu starten“ unter Einstellungen → Addons. Der Knopf prüft vorher die
  Lizenz und sieht nach Paketen, „Jetzt nachsehen“ ebenso. Die API beendet sich, Docker startet sie per
  `restart: unless-stopped` neu (wie „System neu starten“ unter Einstellungen → Lizenz, der immer neu startet). Jeder Neustart
  setzt wartende Pakete ein; was er ändert, steht vorher in beiden Einstellungsseiten im blauen Hinweis.
- **Sofort statt nachts** (Testsystem, `docker-compose.test.yml`): `Addons:ApplyImmediately=true` startet gleich neu, wenn etwas
  wartet, frühestens drei Minuten nach dem Start; dazu `Addons:CheckMinutes` kurz (1 bis 1440, Standard 360). Der Grund steht als
  Text in `plugins/.status.json` (`lastImmediateRestart`: wartende Pakete mit Version, Rückkehr, Freischaltung). Wartet nach
  dem Neustart genau dasselbe noch (Paket gescheitert, Sicherung fehlgeschlagen), bleibt es bei der Nacht, kein Neustart im
  Kreis; eine neue Version löst wieder einen aus. Produktive Instanzen lassen den Schalter aus.
- **Zurückholen**: Knopf je Addon, wird beim nächsten Start ausgeführt (geladene DLLs werden nie verschoben). Das Addon wird
  danach nicht mehr automatisch aktualisiert, bis ein Admin es wieder freigibt.
- **Voraussetzungen**: Plugin-Ordner beschreibbar eingebunden (ohne `:ro`, alle Compose-Dateien seit dieser Version), eigenes
  `PLUGINS_DIR` je Instanz, `pg_dump` im Image (Dockerfile installiert `postgresql-client`, Version passend zum
  Datenbankserver oder neuer).
- **Schalter**: `Addons:AutoUpdate=false` (nur noch per Knopf), `Addons:ApplyImmediately`, `Addons:CheckMinutes`,
  `Addons:BackupBeforeApply=false`, `Addons:BackupPath`,
  `Addons:RequireSignature=true` (nur noch signierte Pakete laden, von Hand abgelegte Addons fallen dann weg).
- **Anzeige**: `GET /api/admin/addon-packages` (Admin) mit installierten, wartenden und angebotenen Addons, freigeschalteten ohne
  Paket auf dem Lizenzserver (`withoutPackage`, nur von Hand installierbar), Fehlern und letzter
  Sicherung; Zustand in `plugins/.status.json`, keine Migration.

## 8. Stripe für Addons

Addons mit eigener Bezahlung (z. B. ein Shop) nutzen den Stripe-Zugang des Betreibers aus **Einstellungen → Online-Zahlung
(Stripe)** und den Webhook des Kerns. Eigene Schlüsselfelder oder ein eigener Webhook-Endpunkt sind nicht nötig. Weil Addons
die Typen des Kerns nicht kennen, läuft alles über die `IConfiguration` und .NET-Typen (kein neuer Vertrag in plugin-contracts).
Einrichtung und Ablauf im Kern: [stripe.md](stripe.md).

**Schlüssel:** `IConfiguration["Stripe:SecretKey"]` enthält den geheimen Schlüssel, solange Stripe eingeschaltet ist, sonst
ist der Wert leer. Bei jeder Verwendung neu lesen (nicht beim Start merken): Er ändert sich ohne Neustart, sobald der Admin
speichert. `IConfiguration["Stripe:WebhookConfigured"]` ist `"true"`, wenn dazu ein Webhook-Geheimnis hinterlegt ist, also
Ereignisse ankommen; sonst `"false"`. Das Signaturgeheimnis selbst bekommt ein Addon nicht, die Signatur prüft der Kern.
Der Schlüssel gehört nie in Protokolle, Antworten oder Fehlermeldungen.

**Ereignisse:** Der Kern nimmt `POST /api/stripe/webhook` an, prüft die Signatur und ruft danach jeden Verarbeiter auf, der
als Keyed Service unter `"LarpArt.Stripe.Events"` registriert ist:

```csharp
// in IPluginModule.ConfigureServices
services.AddKeyedSingleton<Func<string, JsonElement, CancellationToken, Task>>("LarpArt.Stripe.Events",
    (provider, _) => async (type, stripeEvent, ct) =>
    {
        if (type != "checkout.session.completed") return;
        var session = stripeEvent.GetProperty("data").GetProperty("object");
        // nur eigene Sessions: metadata.source ist das Kennzeichen des Addons
        if (!session.TryGetProperty("metadata", out var meta) || !meta.TryGetProperty("source", out var source)
            || source.GetString() != "shop-addon") return;
        using var scope = provider.GetRequiredService<IServiceScopeFactory>().CreateScope();
        // … Bestellung als bezahlt markieren (mehrfach aufrufbar!)
    });
```

Parameter: Ereignistyp (z. B. `checkout.session.completed`), das ganze Ereignis als `JsonElement` (eine Kopie, darf behalten
werden), Abbruch-Token.

Regeln:

- **Eigene Kennzeichnung:** Jede eigene Session bekommt `metadata[source]` mit einem eigenen Wert (nicht `larp-art-web`,
  das ist der Kern). Der Verarbeiter überliest alles andere. Alle Verarbeiter bekommen alle Ereignisse, auch die des Kerns
  und anderer Addons.
- **Mehrfach aufrufbar:** Stripe stellt Ereignisse mehrfach zu, und nach einem Fehler irgendeines Verarbeiters noch einmal an
  alle. Die Verarbeitung muss dasselbe Ereignis also beliebig oft vertragen (z. B. Session-Id als eindeutiger Schlüssel).
- **Fehler:** Wirft ein Verarbeiter, protokolliert der Kern das, ruft die übrigen trotzdem auf und antwortet Stripe mit 500;
  Stripe wiederholt das Ereignis später. Nur werfen, wenn eine Wiederholung helfen kann.
- **Schnell antworten:** Stripe wartet nur wenige Sekunden auf die Antwort. Längeres in den Hintergrund legen.
- **Ereignisse abonnieren:** Der Webhook in Stripe liefert nur die dort ausgewählten Ereignisse. Braucht ein Addon weitere
  als die des Kerns (siehe stripe.md), nennt es sie in seiner Anleitung; der Betreiber wählt sie am selben Webhook-Ziel aus.
- **Beträge und Zuordnung** prüft das Addon selbst: Betrag serverseitig berechnen, beim Verbuchen `amount_total`,
  `currency` und `payment_status == "paid"` der Session prüfen. Für Zahlungsarten mit späterem Geldeingang zusätzlich
  `checkout.session.async_payment_succeeded` behandeln.
- **Rückkehradressen** (`success_url`, `cancel_url`) ohne Zugangscodes oder andere Geheimnisse bauen, sie gehen an Stripe.

## 9. Addon-Widgets in Contentseiten

Ein Addon kann den Contentseiten **einzelne Bausteine** anbieten (z. B. der Onlineshop eine Highlight-Gruppe), ohne dass der Kern
das Addon kennt. Dafür gibt es genau einen generischen Blocktyp, `addon-widget` (`types/blocks.ts`, `components/AddonWidget.tsx`,
`hooks/useAddonWidgets.ts`, Lesen und Prüfen des Katalogs in `utils/addonWidgets.ts`); die Bausteine selbst liefert das Addon.
Format und Regeln sind dieselben wie in `larp-art-base`: Ein Addon, das dort Widgets anbietet, funktioniert hier unverändert.
Der feste Block `shop` (Anreißer mit drei Produkten) bleibt daneben bestehen.

1. **Katalog:** Das Addon liefert `widgets.json` unter `<Addon-Pfad>/widgets.json` oder, ohne eigene Oberfläche unter diesem
   Pfad, aus seiner API unter `/api/<Addon-Pfad>/widgets.json`. Der Addon-Pfad ist der kebab-case-Plugin-Key (`Shop` → `/shop`,
   `PnpDisplay` → `/pnp-display`). Der Host fragt erst die eine, dann die andere Adresse; der Ort, an dem der Katalog lag, ist die
   Basis für alle `path`-Angaben darin (Katalog unter `/api/shop/widgets.json` und `path: "app/widgets/highlights"` ergibt
   `/api/shop/app/widgets/highlights`). Die Antwort muss als JSON ausgeliefert werden (`Content-Type` mit `json`), alles andere
   gilt als „kein Katalog“.
2. **Editor:** Er fragt `GET /api/plugins` (anonym, nur die Keys) und ruft für jedes installierte Addon dessen Katalog ab; Addons
   ohne gültigen Katalog werden übersprungen. Nur wenn mindestens ein Katalog mit Widgets da ist, steht „Addon-Widget“ in der
   Blockauswahl. Der Admin wählt Addon, Widget und Parameter, das Formular entsteht aus dem Katalog.
3. **Gespeichert** wird im Block nur `{ "type": "addon-widget", "addon": "<Plugin-Key>", "widget": "<id>", "params": { … },
   "fullWidth": true|false }`, **nie eine Adresse**. Die Anzeige löst das gegen den Katalog auf; ein unbekanntes Widget oder ein
   nicht (mehr) installiertes Addon zeigt nichts. Mit in die Adresse gehen nur Parameter, die der Katalog nennt (gespeicherter
   Wert, sonst `default`).
4. **Anzeige:** als `<iframe>` von derselben Domain (`<Basis>/<path>?<Parameter>`; die CSP erlaubt das mit `frame-src 'self'`
   und `frame-ancestors 'self'`, unter `/api/` sind Inline-Skripte erlaubt, sonst nicht). Der Rahmen ist eingeschränkt
   (`sandbox`: Skripte, gleiche Origin, neue Fenster, Wechsel des Hauptfensters nur per Klick): keine Formulare, keine Dialoge.
   Links im Widget brauchen deshalb `target="_top"`. Die Anmeldung liest das Widget bei Bedarf selbst aus dem `localStorage`
   (`auth_token`).
5. **Höhenprotokoll:** Die Höhe meldet das Widget selbst, beim Laden und bei jeder Änderung:
   `window.parent.postMessage({ type: 'larp-widget-height', height: <Pixel> }, window.location.origin)`. Der Host nimmt das nur
   vom eigenen Rahmen und von derselben Origin an und begrenzt den Wert auf 40 bis 100 000 px; bis zur ersten Meldung ist der
   Rahmen 240 px hoch, einen eigenen Bildlauf hat er nicht. Gemeldet wird die Höhe des Inhalts (z. B. die eines umschließenden
   Elements per `ResizeObserver`), nicht `documentElement.scrollHeight`: Das ist nie kleiner als der Rahmen selbst, der Rahmen
   würde also nicht wieder kleiner.
6. **Volle Breite** (Haken am Block, Feld `fullWidth`): Auf Seiten mit Bühne steht der Rahmen dann ohne Rand über die ganze
   Fensterbreite, außerhalb der Inhaltsspalte (1100 px, Innenabstand 2 rem); Breite und Rahmen des Blocks gelten dabei nicht, eine
   Überschrift steht in der Inhaltsspalte darüber. Der Host hängt dafür `fullWidth=1` an die Adresse; das Widget soll dann
   Leisten über die ganze Breite ziehen und seinen übrigen Inhalt selbst in eine Spalte setzen (`max-width: 1100px`,
   Innenabstand 2 rem). Der Parametername `fullWidth` ist deshalb für Katalog-Parameter reserviert. Auf Seiten ohne Bühne
   (schlichtes Layout, Events-Seite) hat der Haken keine Wirkung, der Parameter wird dort nicht angehängt.

Katalogformat:

```json
{
  "title": "Onlineshop",
  "widgets": [
    {
      "id": "highlights", "title": "Highlight-Gruppe", "description": "…", "path": "app/widgets/highlights",
      "params": [
        { "key": "group", "label": "Gruppe", "type": "select", "required": true,
          "optionsUrl": "/api/shop/widgets/options/groups", "emptyLabel": "Gruppe wählen" },
        { "key": "limit", "label": "Anzahl", "type": "number", "default": "6", "min": 1, "max": 12 }
      ]
    }
  ]
}
```

- Ein Widget braucht `id`, `title` und `path`. `path` ist relativ zur Basis: kein führendes `/`, kein `..`, kein `://`, kein
  `\`. Einträge, die das nicht erfüllen, werden einzeln übergangen.
- Ein Parameter braucht `key` (nur Buchstaben, Ziffern, `_`, `-`), `label` und `type`: `text`, `number`, `select` oder
  `boolean`. Werte werden immer als Text übergeben, `boolean` als `"true"`/`"false"`. `required` kennzeichnet das Feld im
  Editor nur mit einem Stern.
- Auswahllisten stehen entweder fest in `options` (`[{ "value", "label" }]`) oder kommen von einem öffentlichen Endpunkt des
  Addons (`optionsUrl`, absoluter Pfad auf dieser Domain, Antwort `[{ "value", "label" }]`). Ein Parameter mit einer
  `optionsUrl` auf eine andere Domain entfällt.
- `title`, `description`, `label` und `emptyLabel` zeigt der Editor so, wie sie im Katalog stehen; für andere Sprachen sorgt das
  Addon. Die gespeicherten Parameter sind Einstellungen, keine Texte der Seite: Sie werden nicht übersetzt und erscheinen nicht
  unter Einstellungen → Sprachen & Texte → Eigene Inhalte (`ContentSources` lässt `params` dieser Blöcke aus). Die Überschrift
  des Blocks wird übersetzt wie bei jedem Block.
- `adminLinks` (Kacheln im Admin-Dashboard von `larp-art-base`) liest dieser Host nicht; hier melden Addons Menü- und
  Dashboard-Einträge über `addon.json` an (Abschnitt 6). Ein Katalog darf sie trotzdem enthalten.

Weil Editoren die Parameter pflegen, muss das Widget sie **wie Nutzereingaben behandeln** (prüfen, bevor sie in einen
API-Pfad oder in HTML einfließen).

## Offene Punkte (bewusst noch nicht umgesetzt)

- **PluginContracts-Umstellung auf das Package**: in allen drei Kern-Repos (`base`, `web`,
  `tickets`) sowie im Shop-Addon erledigt. Dieses Repo steht seit 2026-11-26 auf **1.5.0** (Addon-Pakete).
- **Lizenzprüfung** (seit 2026-11-25, wie `larp-art-base`): Schlüssel unter Einstellungen → Lizenz (`SiteSettings.LicenseKey`,
  `PUT /api/licensing/key`, Vorrang) oder als Docker-Secret `secrets/Licensing__Key`, Domain aus `SITE_URL`. Program.cs liest den
  eingetragenen Schlüssel vor dem Loader per SQL; „System neu starten“ (`POST /api/admin/system/restart`, Admin) beendet die API,
  Docker startet sie per `restart: unless-stopped` neu. Beim Start lädt der Loader nur Addons, die die Lizenz freischaltet (`*` = alle, Probephase); ist der
  Lizenzserver nicht erreichbar, werden alle geladen. **Gesperrt wird nie:** ohne gültige Lizenz zeigt jede öffentliche
  Seite einen Hinweis, das Admin-Dashboard eine Kachel (`LicensingController`: `GET /api/licensing/status` öffentlich,
  `GET details` und `POST check` nur Admin). Token gelten 14 Tage, nur mit dem in plugin-contracts eingebauten Schlüssel
  und für die eigene Domain; letzte Bestätigung in `SiteSettings.LicenseSnapshotJson` (übersteht Neustarts).
  `[RequireLicense]` auf Addon-Controllern ist noch nicht verbreitet.
- **SignalR-Hubs in Addons** (`IPluginModule.ConfigureEndpoints`, PluginContracts 1.2.0) gibt es
  bisher nur in `larp-art-base`: der Host-Aufruf vor `app.Run()` und der generische `/hubs/`-
  WebSocket-Block im internen nginx fehlen hier. Das PnP-Display-Addon (Live-Meisterschirme) läuft
  deshalb nur auf base-Instanzen; für `web`/`tickets` wäre dieselbe kleine Erweiterung nachzuziehen
  (Beschreibung: `larp-art-base/docs/addon-plugins.md`, Abschnitt 4a).
- **Frontend-Pendant (rudimentär gelöst)**: Für einfache Addon-Oberflächen gibt es jetzt einen
  generischen Iframe-Mechanismus statt eines echten JS-Bundle-Loaders: `IPluginModule` hat ein
  optionales `AdminWidgetPath` (z.B. `/api/license/widget`), das Addon liefert dort eine
  komplett eigenständige HTML-Seite (Controller-Action, `Content(html, "text/html")` — kein
  Frontend-Build nötig). `GET /api/admin/plugins` listet alle geladenen Addons samt Pfad, das
  generische `AddonWidgetPage.tsx` bindet das per `<iframe>` ein — der Kern kennt dabei nie den
  Inhalt, nur den Pfad. Da JWTs hier im localStorage (nicht als Cookie) liegen und ein simples
  `<iframe src="...">` keinen Authorization-Header mitschicken kann, wird der Token zusätzlich
  als `?access_token=`-Query-Parameter akzeptiert (siehe `Program.cs`,
  `JwtBearerEvents.OnMessageReceived`, analog zum etablierten SignalR-Muster). Für tief in die
  Kern-UI integrierte Addon-Oberflächen (eigene Navigation, gemeinsamer State) reicht das nicht
  — dafür bräuchte es weiterhin einen echten JS-Bundle-Loader, der noch aussteht.
- **Referenzimplementierungen**:
  - `LicenseWidget` (im `licensetool`-Repo, `addons/license-widget/`) — zeigt Lizenzstatus/
    gebuchte Addons der Instanz an, reiner Admin-Iframe-Widget-Anwendungsfall.
  - `Shop` (`larp-art/addons/shop`) — generischer Item-Shop (aktuell für Merchandise genutzt),
    zusätzlich zum Admin-Iframe-Widget auch eine **öffentliche Storefront**
    (`/shop`, `/shop/:slug`, `/shop/warenkorb`) als eigener, separat gebauter Frontend-Container,
    per nginx-Routing in die Instanz eingehängt — der Iframe-Mechanismus oben deckt nur den
    Admin-Teil ab, für öffentliche Seiten taugt er nicht (kein SEO, kein sauberer
    Warenkorb-Zustand über Seiten hinweg, Nested-Scroll auf Mobilgeräten). Siehe README dort für
    das nginx-Snippet.
