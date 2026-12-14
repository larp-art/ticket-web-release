using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Andockpunkte dieses Hosts (siehe docs/addon-plugins.md, "Andockpunkte"): Stellen in Menüs und auf Dashboards, an denen ein
/// Addon-Eintrag erscheinen kann. Ein Addon nennt in seiner addon.json je Eintrag die gewünschten Stellen; als Vorgabe gilt die erste,
/// die dieser Host kennt. Der Admin legt unter Einstellungen → Addons fest, an welchen Stellen ein Eintrag tatsächlich erscheint
/// (beliebig viele, auch andere als die Vorgabe). So landet dasselbe Addon in Hosts mit anderem Menü (z. B. base ohne Locations)
/// an einer passenden Stelle.
/// </summary>
public static class AddonSlots
{
    /// <summary>Backend: oberste Leiste, nach den festen Punkten.</summary>
    public const string AdminNav = "admin.nav";
    /// <summary>Backend: Menü "Einstellungen", nach "Seiten".</summary>
    public const string AdminSettings = "admin.settings";
    /// <summary>Backend: Unterpunkt von "Locations" im Menü "Einstellungen" (und Knopf auf der Locations-Seite).</summary>
    public const string AdminSettingsLocations = "admin.settings.locations";
    /// <summary>
    /// Backend: Knopf im Zeltplatz-Zeichner eines Areals (Spielerverteilung). Der Pfad darf die Platzhalter {slug} (Veranstaltung)
    /// und {positionId} (Areal) enthalten; ist eine Fläche gewählt, hängt der Zeichner ?shape=&lt;Id&gt; an.
    /// </summary>
    public const string AdminDistributionPlan = "admin.distribution.plan";
    /// <summary>Backend: Kacheln auf dem Dashboard.</summary>
    public const string AdminDashboard = "admin.dashboard";
    /// <summary>Orga-Bereich: Kacheln oben auf dem Orga-Dashboard.</summary>
    public const string OrgaDashboard = "orga.dashboard";
    /// <summary>Webseite: Hauptmenü für angemeldete Besucher.</summary>
    public const string SiteNav = "site.nav";

    /// <summary>Alle Stellen dieses Hosts, in der Reihenfolge der Einstellungsseite.</summary>
    public static readonly IReadOnlyList<string> All = [AdminNav, AdminSettings, AdminSettingsLocations, AdminDistributionPlan, AdminDashboard, OrgaDashboard, SiteNav];

    /// <summary>Stellen der öffentlichen Webseite — dort gibt es kein Backend-Menü, Einträge öffnen immer als eigene Seite.</summary>
    public static bool IsSite(string slot) => slot.StartsWith("site.", StringComparison.Ordinal);
}

/// <summary>Wie ein Eintrag aus Backend-Menü oder -Dashboard heraus öffnet.</summary>
public static class AddonDisplay
{
    /// <summary>Als eigene Seite, ohne Backend-Menü (bisheriges Verhalten).</summary>
    public const string Page = "page";
    /// <summary>Unter dem Backend-Menü eingebettet (Seite /admin/addons/open/&lt;Key&gt;/&lt;id&gt;).</summary>
    public const string Embedded = "embedded";

    public static bool IsValid(string? d) => d is Page or Embedded;

    /// <summary>Seiten des Backends selbst (z. B. /admin/addons/plugins/Shop) stehen ohnehin unter dem Menü.</summary>
    public static bool IsBackendPath(string path) => path == "/admin" || path.StartsWith("/admin/", StringComparison.Ordinal);
}

/// <summary>Text in Deutsch, optional Englisch (addon.json: "Text" oder { "de": "…", "en": "…" }).</summary>
public record AddonText(string De, string? En = null)
{
    public static AddonText? From(JsonElement? e, int maxLength)
    {
        if (e is not { } v) return null;
        string? de = null, en = null;
        if (v.ValueKind == JsonValueKind.String) de = v.GetString();
        else if (v.ValueKind == JsonValueKind.Object)
        {
            if (v.TryGetProperty("de", out var d) && d.ValueKind == JsonValueKind.String) de = d.GetString();
            if (v.TryGetProperty("en", out var n) && n.ValueKind == JsonValueKind.String) en = n.GetString();
        }
        de = Clean(de, maxLength) ?? Clean(en, maxLength);
        return de == null ? null : new AddonText(de, Clean(en, maxLength));
    }

    static string? Clean(string? s, int max)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        return s.Length > max ? s[..max] : s;
    }
}

/// <param name="Type">"menu" oder "tile" — wie das Addon den Eintrag gedacht hat; der Admin kann ihn trotzdem an jede Stelle setzen.</param>
/// <param name="Slots">Gewünschte Stellen in Reihenfolge (Kacheln ohne Angabe: admin.dashboard).</param>
/// <param name="Slot">Die erste davon, die dieser Host kennt (Vorgabe) — null: hier gibt es keinen passenden Platz.</param>
/// <param name="DefaultDisplay">Vorgabe für das Öffnen aus dem Backend: "page" oder "embedded" (siehe AddonDisplay).</param>
public record AddonDockItem(
    string Id, string Type, IReadOnlyList<string> Slots, string? Slot, AddonText Label, AddonText? Description, string? Icon,
    string Path, bool DefaultEnabled, IReadOnlyList<string> Roles, string DefaultDisplay = AddonDisplay.Page);

/// <param name="FromFile">false = Standard-Anzeige des Hosts für Addons ohne addon.json (siehe AddonDocks.Legacy).</param>
public record AddonManifest(
    string Key, AddonText? DisplayName, string? Version, AddonText? Description, string? Icon, string? AppPath,
    IReadOnlyList<AddonDockItem> Dock, bool FromFile);

/// <summary>
/// Liest die addon.json eines Addons (liegt neben der DLL in plugins/&lt;Key&gt;/) und prüft sie. Ein Addon kann damit nur
/// <b>eigene</b> Einträge anmelden: Die Key-Angabe muss zum Modul passen, jeder Eintrag ist über "&lt;Key&gt;:&lt;id&gt;" eindeutig, und
/// der Host hängt die Einträge nur an — feste Menüpunkte und Einträge anderer Addons kann ein Addon weder ersetzen noch ausblenden.
/// Ungültige Einträge werden einzeln verworfen (mit Warnung), ein kaputtes addon.json lässt das Addon selbst weiterlaufen.
/// </summary>
public static partial class AddonDocks
{
    public const string FileName = "addon.json";
    const int MaxItems = 20;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex IdPattern();

    /// <summary>Nur Pfade dieser Seite: "/…", nicht "//host", keine Backslashes, kein Schema, keine Leerzeichen.</summary>
    public static bool IsLocalPath(string? p) =>
        p is { Length: > 0 and <= 300 } && p[0] == '/' && !p.StartsWith("//") && !p.Contains('\\') && !p.Contains("://")
        && !p.Any(char.IsWhiteSpace);

    public static AddonManifest? Parse(string json, string moduleKey, List<string> warnings)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException ex) { warnings.Add($"{FileName} ist kein gültiges JSON: {ex.Message}"); return null; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { warnings.Add($"{FileName} muss ein JSON-Objekt sein."); return null; }
            var key = Str(root, "key");
            if (key != null && key != moduleKey)
            {
                warnings.Add($"{FileName} gehört zu '{key}', das Addon heißt '{moduleKey}' — Datei wird ignoriert.");
                return null;
            }
            var appPath = Str(root, "app");
            if (appPath != null && !IsLocalPath(appPath)) { warnings.Add($"'app' ist kein Pfad dieser Seite: {appPath}"); appPath = null; }

            var items = new List<AddonDockItem>();
            if (root.TryGetProperty("dock", out var dock) && dock.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in dock.EnumerateArray())
                {
                    if (items.Count >= MaxItems) { warnings.Add($"Mehr als {MaxItems} Einträge in 'dock' — der Rest wird ignoriert."); break; }
                    var item = ParseItem(e, appPath, warnings);
                    if (item == null) continue;
                    if (items.Any(i => i.Id == item.Id)) { warnings.Add($"Eintrag '{item.Id}' doppelt — nur der erste gilt."); continue; }
                    items.Add(item);
                }
            }

            return new AddonManifest(moduleKey, AddonText.From(Prop(root, "displayName"), 60), Str(root, "version") is { Length: <= 30 } v ? v : null,
                AddonText.From(Prop(root, "description"), 400), Icon(root), appPath, items, FromFile: true);
        }
    }

    static AddonDockItem? ParseItem(JsonElement e, string? appPath, List<string> warnings)
    {
        if (e.ValueKind != JsonValueKind.Object) { warnings.Add("Eintrag in 'dock' ist kein Objekt."); return null; }
        var id = Str(e, "id");
        if (id == null || !IdPattern().IsMatch(id)) { warnings.Add($"Ungültige id '{id}' (erlaubt: a-z, 0-9, -, höchstens 40 Zeichen)."); return null; }
        var type = Str(e, "type");
        if (type is not ("menu" or "tile")) { warnings.Add($"Eintrag '{id}': type muss 'menu' oder 'tile' sein."); return null; }
        var label = AddonText.From(Prop(e, "label"), 40);
        if (label == null) { warnings.Add($"Eintrag '{id}': label fehlt."); return null; }
        var path = Str(e, "path") ?? appPath;
        if (!IsLocalPath(path)) { warnings.Add($"Eintrag '{id}': path ist kein Pfad dieser Seite."); return null; }

        IReadOnlyList<string> slots = Prop(e, "slots") is { ValueKind: JsonValueKind.Array } arr
            ? arr.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!).Take(10).ToList()
            : Str(e, "slot") is { } one ? [one] : [];
        if (slots.Count == 0 && type == "tile") slots = [AddonSlots.AdminDashboard];
        var slot = slots.FirstOrDefault(AddonSlots.All.Contains);
        var display = Str(e, "display");
        if (display != null && !AddonDisplay.IsValid(display)) warnings.Add($"Eintrag '{id}': display muss 'page' oder 'embedded' sein — es gilt 'page'.");
        var roles = Prop(e, "roles") is { ValueKind: JsonValueKind.Array } r
            ? r.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length is > 0 and <= 100).ToList()
            : [];
        var enabled = Prop(e, "default") is not { ValueKind: JsonValueKind.False };
        return new AddonDockItem(id, type, slots, slot, label, AddonText.From(Prop(e, "description"), 200), Icon(e), path!, enabled, roles,
            display == AddonDisplay.Embedded ? AddonDisplay.Embedded : AddonDisplay.Page);
    }

    static JsonElement? Prop(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v : null;
    static string? Str(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString()?.Trim() : null;
    static string? Icon(JsonElement e) => Str(e, "icon") is { Length: > 0 and <= 8 } i ? i : null;

    /// <summary>
    /// Standard-Anzeige für Addons ohne addon.json — genau das, was der Host vor den Andockpunkten fest eingebaut hatte (Shop als
    /// Menüpunkt, sonst eine Dashboard-Kachel für jedes Addon mit eigener Admin-Seite). Übergang, bis die Addons eine eigene addon.json
    /// mitbringen (Liste im Vault, Projekte/Addon-Andockpunkte.md); eine addon.json hat immer Vorrang. Auch diese Einträge lassen sich
    /// unter Einstellungen → Addons an andere Stellen setzen oder ausblenden.
    /// </summary>
    public static AddonManifest Legacy(string key, string displayName, string? adminWidgetPath)
    {
        var name = new AddonText(displayName);
        var widgetPage = $"/admin/addons/plugins/{key}";
        List<AddonDockItem> items = key switch
        {
            "Shop" => [Menu("menu", name, widgetPage)],
            _ when adminWidgetPath == null => [],
            "SlotMachine" => [Tile("kachel", name, "🎰", "/api/slot-machine/app/")],
            "BankSync" => [Tile("kachel", name, "🏦", "/api/bank-sync/app/")],
            "Webmail" => [Tile("kachel", name, "✉️", "/admin/postfach")],
            "QrCode" => [Tile("kachel", name, "🔳", widgetPage)],
            _ => [Tile("kachel", name, "🧩", widgetPage)],
        };
        return new AddonManifest(key, name, null, null, items.FirstOrDefault(i => i.Icon != null)?.Icon, null, items, FromFile: false);

        static AddonDockItem Menu(string id, AddonText label, string path) =>
            new(id, "menu", [AddonSlots.AdminNav], AddonSlots.AdminNav, label, null, null, path, true, []);
        static AddonDockItem Tile(string id, AddonText label, string icon, string path) =>
            new(id, "tile", [AddonSlots.AdminDashboard], AddonSlots.AdminDashboard, label, null, icon, path, true, []);
    }

    /// <summary>Schlüssel der Admin-Einstellung (Stellen und Darstellung) eines Eintrags.</summary>
    public static string SettingKey(string addonKey, string itemId) => $"{addonKey}:{itemId}";
}
