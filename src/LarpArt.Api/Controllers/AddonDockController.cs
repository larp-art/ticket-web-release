using System.Text.Json;
using LarpArt.Api.Plugins;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Andockpunkte der Plugin-Addons (siehe docs/addon-plugins.md, "Andockpunkte"): Menüeinträge und Dashboard-Kacheln, die ein Addon
/// in seiner addon.json anmeldet (bzw. die Standard-Anzeige für Addons ohne addon.json). Der Admin legt unter Einstellungen → Addons
/// je Eintrag fest, an welchen Stellen er erscheint (beliebig viele der AddonSlots dieses Hosts, auch keine) und ob er aus dem
/// Backend als eigene Seite oder unter dem Backend-Menü öffnet. Gespeichert wird nur, was von der Vorgabe des Addons abweicht
/// (SiteSettings.AddonDockJson). Der Kern kennt dabei kein Addon beim Namen — nur die Liste aus PluginLoader.
/// </summary>
[ApiController]
public class AddonDockController(IReadOnlyList<LoadedPlugin> plugins, AppDbContext db) : ControllerBase
{
    static readonly JsonSerializerOptions StoreJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Sichtbare Einträge, je Stelle einer (ein Eintrag an zwei Stellen kommt zweimal). Für jede angemeldete Rolle; Rechte prüft die
    /// Zielseite des Addons.
    /// </summary>
    [HttpGet("api/plugins/dock")]
    [Authorize]
    public async Task<IActionResult> GetDock(CancellationToken ct)
    {
        var choices = await LoadChoicesAsync(ct);
        // Auch auf Veranstaltungen eingeschränkte Rollen zählen (RoleClaims.All): ein Menüeintrag oder eine Kachel hängt an keiner
        // Veranstaltung, die Rechte prüft ohnehin die Zielseite.
        var roles = RoleClaims.All(User);
        var items = plugins
            .SelectMany(p => p.Dock.Dock.Select(i => (p, i, r: Resolve(choices, AddonDocks.SettingKey(p.Module.Key, i.Id), i))))
            .Where(x => x.i.Roles.Count == 0 || x.i.Roles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            .SelectMany(x => x.r.Slots.Select(slot => new AddonDockItemDto(x.p.Module.Key, x.i.Id, x.i.Type, slot, x.i.Label,
                x.i.Description, x.i.Icon ?? x.p.Dock.Icon, x.i.Path, x.r.Display)));
        return Ok(items);
    }

    /// <summary>Alle installierten Addons mit Beschreibung, eigener Einstellungsseite und ihren Andockpunkten (für Einstellungen → Addons).</summary>
    [HttpGet("api/admin/addons")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetAddons(CancellationToken ct)
    {
        var choices = await LoadChoicesAsync(ct);
        return Ok(plugins.Select(p =>
        {
            var m = p.Dock;
            return new AddonInfoDto(
                p.Module.Key, m.DisplayName ?? new AddonText(p.Module.DisplayName), m.Version, m.Description, m.Icon,
                m.AppPath, p.Module.AdminWidgetPath, m.FromFile,
                m.Dock.Select(i =>
                {
                    var r = Resolve(choices, AddonDocks.SettingKey(p.Module.Key, i.Id), i);
                    return new AddonDockSettingDto(i.Id, i.Type, i.Label, i.Icon ?? m.Icon, i.Path, Defaults(i), r.Slots, i.DefaultDisplay,
                        r.Display, Embeddable: !AddonDisplay.IsBackendPath(i.Path));
                }).ToList());
        }).OrderBy(a => a.DisplayName.De, StringComparer.CurrentCultureIgnoreCase));
    }

    /// <summary>
    /// Stellen und Darstellung speichern: { "&lt;Addon-Key&gt;:&lt;Eintrag-Id&gt;": { "slots": [...], "display": "page"|"embedded" } };
    /// fehlende Felder bleiben, wie sie sind; null setzt einen Eintrag auf die Vorgabe des Addons zurück. Nur Einträge installierter
    /// Addons und Stellen dieses Hosts werden angenommen; gespeicherte Werte anderer (auch nicht mehr installierter) Addons bleiben.
    /// </summary>
    [HttpPut("api/admin/addons/dock")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SaveDock([FromBody] Dictionary<string, AddonDockChoiceDto?> changes, CancellationToken ct)
    {
        var known = plugins.SelectMany(p => p.Dock.Dock.Select(i => (Key: AddonDocks.SettingKey(p.Module.Key, i.Id), Item: i)))
            .ToDictionary(x => x.Key, x => x.Item);
        var unknown = changes.Keys.Where(k => !known.ContainsKey(k)).ToList();
        if (unknown.Count > 0) return BadRequest(new { error = L.T("admin.addons.dock.unknownEntry", ("entries", string.Join(", ", unknown))) });
        foreach (var (key, c) in changes)
        {
            if (c == null) continue;
            var bad = (c.Slots ?? []).Where(s => !AddonSlots.All.Contains(s)).ToList();
            if (bad.Count > 0) return BadRequest(new { error = L.T("admin.addons.dock.unknownSlot", ("key", key), ("slots", string.Join(", ", bad))) });
            if (c.Display != null && !AddonDisplay.IsValid(c.Display)) return BadRequest(new { error = L.T("admin.addons.dock.displayInvalid", ("key", key)) });
        }

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null) { settings = new SiteSettings { Id = Guid.NewGuid() }; db.SiteSettings.Add(settings); }
        var stored = ParseRaw(settings.AddonDockJson);
        foreach (var (key, c) in changes)
        {
            var item = known[key];
            if (c == null) { stored.Remove(key); continue; }
            var current = Resolve(Choices(stored), key, item);
            IReadOnlyList<string> slots = c.Slots == null ? current.Slots : AddonSlots.All.Where(c.Slots.Contains).ToList();
            var display = c.Display ?? current.Display;
            if (slots.SequenceEqual(Defaults(item)) && display == item.DefaultDisplay) stored.Remove(key);
            else stored[key] = JsonSerializer.SerializeToElement(new AddonDockChoice(slots.ToList(), display), StoreJson);
        }
        settings.AddonDockJson = stored.Count == 0 ? null : JsonSerializer.Serialize(stored);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    async Task<Dictionary<string, AddonDockChoice>> LoadChoicesAsync(CancellationToken ct) =>
        Choices(ParseRaw(await db.SiteSettings.AsNoTracking().Select(s => s.AddonDockJson).FirstOrDefaultAsync(ct)));

    /// <summary>Gespeicherte Werte roh, damit Einträge nicht installierter Addons beim Speichern unverändert erhalten bleiben.</summary>
    static Dictionary<string, JsonElement> ParseRaw(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Liest die gespeicherten Werte. Ältere Werte (bis 2026-11-05) waren nur an/aus: true = Vorgabe, false = nirgends.</summary>
    static Dictionary<string, AddonDockChoice> Choices(Dictionary<string, JsonElement> raw)
    {
        var result = new Dictionary<string, AddonDockChoice>();
        foreach (var (key, v) in raw)
        {
            switch (v.ValueKind)
            {
                case JsonValueKind.True or JsonValueKind.False: result[key] = new AddonDockChoice(null, null, v.ValueKind == JsonValueKind.True); break;
                case JsonValueKind.Object:
                    List<string>? slots = v.TryGetProperty("slots", out var s) && s.ValueKind == JsonValueKind.Array
                        ? s.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                        : null;
                    var display = v.TryGetProperty("display", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    result[key] = new AddonDockChoice(slots, AddonDisplay.IsValid(display) ? display : null);
                    break;
            }
        }
        return result;
    }

    /// <summary>Stellen nach Vorgabe des Addons: die erste passende dieses Hosts, wenn der Eintrag von Haus aus an ist.</summary>
    static IReadOnlyList<string> Defaults(AddonDockItem item) => item.DefaultEnabled && item.Slot != null ? [item.Slot] : [];

    static (IReadOnlyList<string> Slots, string Display) Resolve(Dictionary<string, AddonDockChoice> choices, string settingKey, AddonDockItem item)
    {
        if (!choices.TryGetValue(settingKey, out var c)) return (Defaults(item), item.DefaultDisplay);
        // Reihenfolge immer wie in AddonSlots.All; Stellen, die dieser Host (nicht mehr) kennt, fallen weg.
        IReadOnlyList<string> slots = c.Slots != null ? AddonSlots.All.Where(c.Slots.Contains).ToList()
            : c.LegacyOn is { } on ? (on && item.Slot != null ? [item.Slot] : [])
            : Defaults(item);
        return (slots, c.Display ?? item.DefaultDisplay);
    }
}

/// <summary>Gespeicherte Wahl des Admins zu einem Eintrag (null = Vorgabe des Addons).</summary>
/// <param name="LegacyOn">Älterer Wert nur an/aus: an = an der Vorgabe-Stelle, auch wenn das Addon den Eintrag von Haus aus aus hat.</param>
public record AddonDockChoice(List<string>? Slots, string? Display, bool? LegacyOn = null);

/// <summary>Änderung aus Einstellungen → Addons; fehlende Felder bleiben, wie sie sind.</summary>
public record AddonDockChoiceDto(List<string>? Slots, string? Display);

/// <param name="Display">"page": eigene Seite ohne Backend-Menü; "embedded": aus dem Backend unter dem Menü (/admin/addons/open/…).</param>
public record AddonDockItemDto(string Addon, string Id, string Type, string Slot, AddonText Label, AddonText? Description, string? Icon,
    string Path, string Display);

/// <param name="DefaultSlots">Stellen nach Vorgabe des Addons (leer: von Haus aus aus, oder dieser Host hat keinen passenden Platz).</param>
/// <param name="Embeddable">false: das Ziel ist selbst eine Seite des Backends und steht ohnehin unter dem Menü.</param>
public record AddonDockSettingDto(string Id, string Type, AddonText Label, string? Icon, string Path, IReadOnlyList<string> DefaultSlots,
    IReadOnlyList<string> Slots, string DefaultDisplay, string Display, bool Embeddable);

/// <param name="HasManifest">false: das Addon bringt noch keine addon.json mit, es gilt die Standard-Anzeige des Hosts.</param>
public record AddonInfoDto(
    string Key, AddonText DisplayName, string? Version, AddonText? Description, string? Icon, string? AppPath, string? AdminWidgetPath,
    bool HasManifest, List<AddonDockSettingDto> Items);
