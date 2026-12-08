using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LarpArt.Domain.Entities;
using LarpArt.Localization;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>Erweiterte Fassung einer eigenen, gepushten Location beim Hub: Jemand hat dort eine Kopie angelegt und ergänzt.</summary>
/// <param name="Current">Beim Hub die aktuelle Version der Location (zuletzt geändert, nicht historisiert).</param>
/// <param name="HistorizedInto">Vom Urheber einer anderen Version untergeordnet: nur noch zum Nachlesen.</param>
public sealed record HubVariant(Guid Id, int Version, DateTime? UpdatedAt, string? Source, string? Author, bool Current = false, Guid? HistorizedInto = null);

/// <summary>Liest und schreibt die gemerkten Fassungen einer Verknüpfung (<see cref="LocationHubLink.VariantsJson"/>) und welche
/// davon die Orga schon gesehen hat (<see cref="LocationHubLink.VariantsHandledJson"/>).</summary>
public static class HubVariants
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Antwort des Hubs (Feld "variants"); null oder kein Feld = keine.</summary>
    public static List<HubVariant> Parse(JsonNode? node)
    {
        var list = new List<HubVariant>();
        foreach (var v in (node as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            if (!Guid.TryParse(LocationHubPull.Text(v, "id"), out var id)) continue;
            var version = v["version"] is JsonValue n && n.TryGetValue<int>(out var i) ? i : 1;
            DateTime? updated = DateTime.TryParse(LocationHubPull.Text(v, "contentUpdatedAt") ?? LocationHubPull.Text(v, "updatedAt"), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var u) ? u : null;
            list.Add(new HubVariant(id, version, updated, Cut(LocationHubPull.Text(v, "source")), Cut(LocationHubPull.Text(v, "author")),
                v["current"] is JsonValue c && c.TryGetValue<bool>(out var current) && current,
                Guid.TryParse(LocationHubPull.Text(v, "historizedInto"), out var into) ? into : null));
        }
        return list.Take(50).ToList();
    }

    private static string? Cut(string? s) => s is { Length: > 200 } ? s[..200] : s;

    public static string? Write(List<HubVariant> variants) => variants.Count == 0 ? null : JsonSerializer.Serialize(variants, Json);

    public static List<HubVariant> Read(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonSerializer.Deserialize<List<HubVariant>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static Dictionary<Guid, int> Handled(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<Guid, int>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Fassungen, auf die hingewiesen wird: neue und seit dem letzten Mal geänderte. Historisierte nicht, ihr Urheber
    /// hat sie selbst zurückgestellt.</summary>
    public static List<HubVariant> Open(LocationHubLink link)
    {
        var handled = Handled(link.VariantsHandledJson);
        return Read(link.VariantsJson).Where(v => v.HistorizedInto == null && handled.GetValueOrDefault(v.Id) < v.Version).ToList();
    }

    /// <summary>Diese Fassung gilt in dieser Version als gesehen (übernommen, als Kopie geladen oder ausgeblendet).</summary>
    public static void MarkHandled(LocationHubLink link, Guid variantId, int version)
    {
        var handled = Handled(link.VariantsHandledJson);
        handled[variantId] = Math.Max(handled.GetValueOrDefault(variantId), Math.Max(1, version));
        // Verschwundene Fassungen nicht ewig mitführen
        var known = Read(link.VariantsJson).Select(v => v.Id).Append(variantId).ToHashSet();
        foreach (var gone in handled.Keys.Where(k => !known.Contains(k)).ToList()) handled.Remove(gone);
        link.VariantsHandledJson = JsonSerializer.Serialize(handled, Json);
    }
}

public partial class LocationHubPull
{
    /// <summary>
    /// Unterschiede zwischen einer eigenen Location und einer erweiterten Fassung vom Hub, je Feld mit beiden Ständen. Verglichen
    /// werden Inhalte; bei Arealen und Dokumenten Namen, Räume und ob ein Grundriss da ist (Bilder selbst sind nicht vergleichbar,
    /// der Hub kodiert sie neu). Was nie an den Hub ging (Dateien ohne Rechteangaben), zählt nicht als Unterschied.
    /// </summary>
    public List<FieldPlan> PlanOwn(HubItem item, Location location)
    {
        var plan = new List<FieldPlan>();
        foreach (var f in Fields)
        {
            var hub = HubValue(f, item.Data);
            var local = LocalValue(f, location);
            if (OwnCompare(f, item.Data) == OwnCompare(f, location)) continue;
            plan.Add(new FieldPlan(f, "conflict", Display(f, hub), Display(f, local)));
        }
        return plan;
    }

    private static string? OwnCompare(string field, JsonObject d) => field switch
    {
        "areas" => Canon(Sorted(Objects(d["areas"]).Select((a, i) => new JsonObject
        {
            ["name"] = Text(a, "name") ?? L.In(Languages.Default, "locationhub.defaults.areaName", ("number", i + 1)), ["plan"] = PlanRef(a) != null,
            ["rooms"] = new JsonArray(Sorted(Objects(a["rooms"]).Select((r, j) => new JsonObject
                { ["name"] = Text(r, "name") ?? L.In(Languages.Default, "locationhub.defaults.roomName", ("number", j + 1)), ["capacity"] = Math.Clamp(IntOf(r["capacity"]) ?? 0, 0, 10_000), ["notes"] = Text(r, "notes") })).ToArray<JsonNode?>()),
        }))),
        "documents" => Canon(HubDocuments(d).Select(x => x.Name.Trim().ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => new JsonObject { ["name"] = n })),
        _ => HubValue(field, d),
    };

    private static string? OwnCompare(string field, Location l) => field switch
    {
        "areas" => Canon(Sorted(l.Areas.Select(a => new JsonObject
        {
            // Grundrisse ohne Rechteangaben gingen nie an den Hub
            ["name"] = a.Name, ["plan"] = a.BackgroundImageUrl != null && LocationFileRights.Shareable(a.FloorPlanLicense, a.FloorPlanAuthor, a.FloorPlanAiGenerated),
            ["rooms"] = new JsonArray(Sorted(a.Rooms.Select(r => new JsonObject
                { ["name"] = r.Name, ["capacity"] = r.Capacity, ["notes"] = Blank(r.Notes) })).ToArray<JsonNode?>()),
        }))),
        "documents" => Canon(l.Documents.Where(WasShared).Select(x => x.FileName.Trim().ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => new JsonObject { ["name"] = n })),
        _ => LocalValue(field, l),
    };

    /// <summary>
    /// Übernimmt Felder einer erweiterten Fassung in die eigene Location. Die Location bleibt eine eigene (kein Wechsel zu
    /// "gezogen"): Der Aufrufer pusht den neuen Stand danach wieder. Erst lädt es alle Dateien; fehlt eine, bleibt das Feld beim
    /// alten Stand (<see cref="PullIssue"/>). Was nie an den Hub ging (Dokumente und Grundrisse ohne Rechteangaben), bleibt stehen.
    /// </summary>
    /// <returns>Übernommene Felder und nicht übernommene Dateien.</returns>
    public async Task<(List<string> Taken, List<PullIssue> Issues)> ApplyOwnAsync(LocationHub hub, HubItem item, Location location,
        IEnumerable<string> fields, Guid userId, CancellationToken ct)
    {
        var take = Fields.Where(fields.Contains).ToList();
        var files = new PullFiles { KeepUnshared = true };
        try
        {
            if (take.Contains("areas")) await LoadPlansAsync(hub, item.Data, files, ct);
            if (take.Contains("documents")) await LoadDocumentsAsync(hub, item.Data, location.Id, userId, files, ct);
            var failed = files.Issues.Where(i => i.Reason == PullIssue.Download).Select(i => i.Field).ToHashSet();
            take.RemoveAll(failed.Contains);
            foreach (var f in take) SetFromHub(f, item.Data, location, files);
            if (string.IsNullOrWhiteSpace(location.Name)) location.Name = item.Name.Length > 0 ? item.Name : L.In(Languages.Default, "locationhub.defaults.locationName");
            location.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            DiscardPlans(files);
            DiscardDocuments(files);
            throw;
        }
        foreach (var path in files.OldDocuments) DeleteFile(path);
        foreach (var url in files.OldPlans) await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, url, CancellationToken.None);
        return (take, files.Issues);
    }
}
