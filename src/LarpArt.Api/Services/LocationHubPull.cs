using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LarpArt.Api.Services;

/// <summary>Ein Datensatz des Hubs (Datentyp locations), wie ihn <c>v1/datasets/locations/records</c> liefert.</summary>
public sealed record HubItem(Guid RecordId, string? Uri, long Revision, string Status, Guid? MergedInto, DateTime? UpdatedAt, string? Source, JsonObject Data)
{
    public string Name => LocationHubPull.Text(Data, "name") ?? "";
    public string? Address => LocationHubPull.AddressOf(Data);
    public (double Lat, double Lng)? Geo => LocationHubPull.GeoOf(Data);
    public string? SourceId => LocationHubPull.Text(Data, "sourceId");
}

/// <summary>Möglicher Treffer beim Anlegen: gleiche Adresse, im Umkreis oder gleicher Name.</summary>
public sealed record HubMatch(HubItem Item, string Reason, double? DistanceMeters, double Score);

/// <summary>Was beim Ziehen mit einem Feld passiert: "take" (Stand des Hubs übernehmen), "keep" (hier bleibt es, wie es ist) oder
/// "conflict" (die Orga entscheidet: "hub" oder "local").</summary>
public sealed record FieldPlan(string Field, string Action, string? Hub, string? Local);

/// <summary>Eingaben beim Anlegen einer neuen Location (für den Abgleich mit dem Hub).</summary>
public sealed record PullInput(string? Name, string? Address, string? Description, double? Latitude, double? Longitude);

/// <summary>
/// Zieht Locations von einem Exchange Hub (z.B. larp-locations.eu): alle, eine aus der Liste oder beim Anlegen als Abgleich.
/// Gezogene Locations merken sich Herkunft und Stand (<see cref="Location.PulledSnapshotJson"/>); beim erneuten Ziehen übernimmt die
/// Instanz Änderungen des Hubs von selbst, wenn das Feld hier unverändert ist, sonst entscheidet die Orga je Feld. Locations
/// laufender und kommender Veranstaltungen ändert das Ziehen nie ohne Rückfrage. Gezogene Locations werden nie zurückgepusht.
/// </summary>
public partial class LocationHubPull(
    AppDbContext db,
    LocationHubSync sync,
    IFileStorageService fileStorage,
    IMemoryCache cache,
    IConfiguration config,
    ILogger<LocationHubPull> logger)
{
    public const double NearbyMeters = 150;
    public const int MaxPages = 40;
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(3);

    /// <summary>Felder in der Reihenfolge, in der die Orga sie sieht.</summary>
    public static readonly string[] Fields = ["name", "address", "description", "types", "maxCapacity", "coordinates", "what3words", "mapsUrl", "links", "areas", "documents"];
    private static readonly string[] InputFields = ["name", "address", "description", "coordinates"];
    /// <summary>Listen-Felder: Werte hier und beim Hub haben verschiedene Form (Dateien), sind also nicht direkt vergleichbar.</summary>
    private static readonly string[] StructuralFields = ["links", "areas", "documents"];

    // ── Abrufen ──────────────────────────────────────────────────────────────

    /// <summary>Alle aktiven Locations des Hubs (zwischengespeichert für ein paar Minuten). Fehlertext statt Liste, wenn der Hub
    /// nicht erreichbar ist oder der Schlüssel fehlt.</summary>
    public async Task<(List<HubItem>? Items, string? Error)> CatalogAsync(LocationHub hub, bool fresh, CancellationToken ct)
    {
        var key = "location-hub-catalog:" + hub.Id;
        if (!fresh && cache.TryGetValue(key, out List<HubItem>? cached) && cached != null) return (cached, null);
        if (await AccessErrorAsync(hub, ct) is { } accessError) return (null, accessError);

        var items = new List<HubItem>();
        long since = 0;
        try
        {
            for (var page = 0; page < MaxPages; page++)
            {
                using var response = await sync.Send(hub, HttpMethod.Get, $"v1/datasets/{LocationHubSync.Dataset}/records?since={since}&limit=500", null, ct);
                var json = await LocationHubSync.ReadJsonAsync(response, ct);
                if (await sync.HandleAuthErrorAsync(hub, response, json, ct)) return (null, hub.LastError ?? "Kein Zugang zum Hub.");
                if (!response.IsSuccessStatusCode) return (null, $"{hub.Name} antwortet {(int)response.StatusCode}: {LocationHubSync.ErrorText(json)}");
                foreach (var r in json?["records"]?.AsArray() ?? [])
                    if (Parse(r) is { Status: "active" } item) items.Add(item);
                var next = json?["nextSince"]?.GetValue<long>() ?? since;
                if (json?["hasMore"]?.GetValue<bool>() != true || next <= since) break;
                since = next;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return (null, $"{hub.Name} ist nicht erreichbar: {e.Message}");
        }
        hub.LastContactAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        cache.Set(key, items, CacheFor);
        return (items, null);
    }

    /// <summary>Ein Datensatz, frisch vom Hub; zusammengeführte folgen dem überlebenden Eintrag.</summary>
    public async Task<(HubItem? Item, string? Error)> RecordAsync(LocationHub hub, Guid recordId, CancellationToken ct)
    {
        if (await AccessErrorAsync(hub, ct) is { } accessError) return (null, accessError);
        try
        {
            for (var hop = 0; hop < 3; hop++)
            {
                using var response = await sync.Send(hub, HttpMethod.Get, $"v1/datasets/{LocationHubSync.Dataset}/records/{recordId}", null, ct);
                var json = await LocationHubSync.ReadJsonAsync(response, ct);
                if (await sync.HandleAuthErrorAsync(hub, response, json, ct)) return (null, hub.LastError ?? "Kein Zugang zum Hub.");
                if (response.StatusCode == HttpStatusCode.NotFound) return (null, $"Diese Location gibt es bei {hub.Name} nicht (mehr).");
                if (!response.IsSuccessStatusCode) return (null, $"{hub.Name} antwortet {(int)response.StatusCode}: {LocationHubSync.ErrorText(json)}");
                var item = Parse(json);
                if (item == null) return (null, $"{hub.Name}: unerwartete Antwort");
                if (item.Status == "merged" && item.MergedInto is { } target) { recordId = target; continue; }
                if (item.Status != "active") return (null, $"Diese Location wurde bei {hub.Name} entfernt.");
                return (item, null);
            }
            return (null, $"{hub.Name}: zu viele Weiterleitungen (zusammengeführte Einträge)");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return (null, $"{hub.Name} ist nicht erreichbar: {e.Message}");
        }
    }

    private async Task<string?> AccessErrorAsync(LocationHub hub, CancellationToken ct)
    {
        if (!hub.Enabled) return $"{hub.Name} ist abgeschaltet (Einstellungen → Location).";
        if (sync.ApiKeyOf(hub) == null) return $"Für {hub.Name} ist noch kein API-Schlüssel hinterlegt (Einstellungen → Location).";
        if (await sync.EnsureAccessAsync(hub, ct, force: hub.Status != LocationHubStatus.Active)) return null;
        return hub.Status == LocationHubStatus.Pending
            ? $"{hub.Name} hat den API-Schlüssel noch nicht freigegeben."
            : hub.LastError ?? $"Kein Zugang zu {hub.Name}.";
    }

    public static HubItem? Parse(JsonNode? r)
    {
        if (r is not JsonObject o || !Guid.TryParse(Text(o, "id"), out var id)) return null;
        var status = Text(o, "status") ?? "active";
        Guid? mergedInto = Guid.TryParse(Text(o, "mergedInto"), out var m) ? m : null;
        DateTime? updated = DateTime.TryParse(Text(o, "contentUpdatedAt") ?? Text(o, "updatedAt"), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var u) ? u : null;
        long revision = o["revision"] is JsonValue rv && rv.TryGetValue<long>(out var rev) ? rev : 0;
        var data = o["data"] as JsonObject ?? [];
        return new HubItem(id, Text(o, "uri"), revision, status, mergedInto, updated, Text(o, "source"), (JsonObject)data.DeepClone());
    }

    // ── Abgleich beim Anlegen ────────────────────────────────────────────────

    /// <summary>Kandidaten für eine neue Location: gleiche Adresse, im Umkreis von 150 m oder gleicher Name; beste zuerst.</summary>
    public static List<HubMatch> Match(IEnumerable<HubItem> items, string? name, string? address, double? lat, double? lng, int max = 5)
    {
        var addr = NormalizeAddress(address);
        var nm = NormalizeName(name);
        var result = new List<HubMatch>();
        foreach (var item in items)
        {
            double? meters = lat is { } la && lng is { } lo && item.Geo is { } g ? DistanceMeters(la, lo, g.Lat, g.Lng) : null;
            if (addr.Length >= 5 && NormalizeAddress(item.Address) == addr)
                result.Add(new HubMatch(item, "address", meters, nm.Length > 0 && NormalizeName(item.Name) == nm ? 1.0 : 0.95));
            else if (meters is { } d && d <= NearbyMeters)
                result.Add(new HubMatch(item, "nearby", meters, Math.Round(0.9 - 0.1 * d / NearbyMeters, 3)));
            else if (nm.Length >= 3 && NormalizeName(item.Name) == nm)
                result.Add(new HubMatch(item, "name", meters, 0.7));
        }
        return result.OrderByDescending(x => x.Score).ThenBy(x => x.DistanceMeters ?? double.MaxValue).Take(max).ToList();
    }

    public static double DistanceMeters(double lat1, double lng1, double lat2, double lng2)
    {
        const double r = 6_371_000;
        double Rad(double x) => x * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLng = Rad(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    public static string NormalizeName(string? s) => Collapse(Fold(s));

    /// <summary>Adresse vergleichbar machen: Kleinschrift, Umlaute ausgeschrieben, "Straße/Strasse/Str." gleich, ohne Satzzeichen
    /// und Landesangabe.</summary>
    public static string NormalizeAddress(string? s)
    {
        var t = Fold(s);
        t = StreetRegex().Replace(t, "str ");
        t = CountryRegex().Replace(t, " ");
        return Collapse(t);
    }

    private static string Fold(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.Trim().ToLowerInvariant().Replace("ß", "ss").Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue");
        var sb = new StringBuilder(t.Length);
        foreach (var c in t) sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return sb.ToString();
    }

    private static string Collapse(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"(strasse|str)(?=\s|\d|$)")] private static partial Regex StreetRegex();
    [GeneratedRegex(@"\b(deutschland|germany|de|oesterreich|austria|schweiz|switzerland)\b\s*$")] private static partial Regex CountryRegex();

    // ── Planen und Übernehmen ────────────────────────────────────────────────

    /// <summary>Was beim Ziehen dieses Datensatzes passiert. Neue Location (target null): alles vom Hub, außer wo die Eingaben beim
    /// Anlegen abweichen (Konflikt). Gezogene Location: Änderungen des Hubs übernehmen, wo hier nichts geändert wurde; sonst
    /// Konflikt. eventProtected = laufende/kommende Veranstaltung, dann wird jede Änderung des Hubs zur Rückfrage.</summary>
    public static List<FieldPlan> Plan(HubItem item, Location? target, PullInput? input, bool eventProtected)
    {
        var plan = new List<FieldPlan>();
        if (target == null)
        {
            foreach (var f in Fields)
            {
                var hub = HubValue(f, item.Data);
                var typed = input == null || !InputFields.Contains(f) ? null : InputValue(f, input);
                if (!string.IsNullOrEmpty(typed) && !string.IsNullOrEmpty(hub) && !SameInput(f, typed, hub))
                    plan.Add(new FieldPlan(f, "conflict", Display(f, hub), typed));
                else if (!string.IsNullOrEmpty(hub))
                    plan.Add(new FieldPlan(f, "take", Display(f, hub), null));
            }
            return plan;
        }

        var snap = Snapshot.Read(target.PulledSnapshotJson);
        foreach (var f in Fields)
        {
            var hub = HubValue(f, item.Data);
            var local = LocalValue(f, target);
            var hubChanged = hub != snap.Hub.GetValueOrDefault(f);
            // Hier geändert, oder beim letzten Ziehen bewusst die eigene Fassung behalten (nur bei einfachen Feldern vergleichbar)
            var localChanged = local != snap.Local.GetValueOrDefault(f)
                               || (!StructuralFields.Contains(f) && snap.Local.GetValueOrDefault(f) != snap.Hub.GetValueOrDefault(f));
            if (!hubChanged) continue;
            // Der Hub hat jetzt genau das, was hier steht: nichts zu tun
            if (local == snap.Local.GetValueOrDefault(f) && hub == local) continue;
            plan.Add(new FieldPlan(f, localChanged || eventProtected ? "conflict" : "take", Display(f, hub), Display(f, local)));
        }
        return plan;
    }

    /// <summary>Zieht den Datensatz: legt eine neue Location an (target null) oder aktualisiert die gezogene. choices: je Konfliktfeld
    /// "hub" oder "local"; fehlt eine Entscheidung, bleibt es wie hier (bzw. wie eingegeben).</summary>
    public async Task<Location> ApplyAsync(LocationHub hub, HubItem item, Location? target, PullInput? input,
        IReadOnlyDictionary<string, string>? choices, bool eventProtected, Guid userId, CancellationToken ct)
    {
        var plan = Plan(item, target, input, eventProtected);
        var location = target;
        if (location == null)
        {
            location = new Location
            {
                Id = Guid.NewGuid(), Name = item.Name.Length > 0 ? item.Name : input?.Name?.Trim() ?? "Location",
                CreatedByUserId = userId == Guid.Empty ? null : userId,
            };
            db.Locations.Add(location);
        }
        location.HubPushDisabled = true;   // Gezogenes nie zurückpushen; Änderungen meldet die Orga beim Hub

        // Neu: zuerst die Eingaben, der Hub ergänzt bzw. ersetzt sie dort, wo die Orga "Larp-Locations" gewählt hat
        if (target == null && input != null)
            foreach (var f in InputFields) SetFromInput(f, input, location);
        foreach (var p in plan)
            if (p.Action == "take" || choices?.GetValueOrDefault(p.Field) == "hub")
                await SetFromHubAsync(hub, p.Field, item.Data, location, userId, ct);
        if (string.IsNullOrWhiteSpace(location.Name)) location.Name = item.Name.Length > 0 ? item.Name : "Location";

        location.PulledFromHubId = hub.Id;
        location.PulledRecordId = item.RecordId;
        location.PulledRecordUri = item.Uri;
        location.PulledRevision = item.Revision;
        location.PulledAt = DateTime.UtcNow;
        location.UpdatedAt = DateTime.UtcNow;
        location.PulledSnapshotJson = Snapshot.Write(
            Fields.ToDictionary(f => f, f => HubValue(f, item.Data)),
            Fields.ToDictionary(f => f, f => LocalValue(f, location)));
        await db.SaveChangesAsync(ct);
        cache.Remove("location-hub-catalog:" + hub.Id);
        return location;
    }

    /// <summary>Gezogene Location mit allen Teilen zum Abgleich laden.</summary>
    public Task<Location?> LoadAsync(Guid id, CancellationToken ct) =>
        db.Locations.Include(l => l.Links).Include(l => l.Documents).Include(l => l.Areas).ThenInclude(a => a.Rooms)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

    /// <summary>Wird die Location von einer laufenden oder kommenden Veranstaltung genutzt?</summary>
    public Task<bool> EventProtectedAsync(Guid locationId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return db.Events.AnyAsync(e => e.LocationId == locationId && e.EndDate >= now, ct);
    }

    /// <summary>Eigene, an diesen Hub gepushte Locations erkennt die Instanz an der Quell-Kennung (https://instanz/l/&lt;id&gt;).</summary>
    public static Guid? OwnLocationId(HubItem item, string siteUrl)
    {
        var prefix = siteUrl.TrimEnd('/') + "/l/";
        var sid = item.SourceId;
        return sid != null && sid.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Guid.TryParse(sid[prefix.Length..], out var id) ? id : null;
    }

    // ── Felder ───────────────────────────────────────────────────────────────

    /// <summary>Vergleichswert eines Felds im Datensatz des Hubs.</summary>
    public static string? HubValue(string field, JsonObject d) => field switch
    {
        "name" => Text(d, "name"),
        "address" => AddressOf(d),
        "description" => Text(d, "description"),
        "types" => string.Join(",", TypeKeys(d).OrderBy(k => k, StringComparer.Ordinal)) is { Length: > 0 } s ? s : null,
        "maxCapacity" => IntOf(d["maxCapacity"])?.ToString(CultureInfo.InvariantCulture),
        "coordinates" => GeoOf(d) is { } g ? Coord(g.Lat, g.Lng) : null,
        "what3words" => What3Words.Normalize(Text(d, "what3words"), out _),
        "mapsUrl" => WebUrl(Text(d, "mapsUrl")),
        "links" => Canon(HubLinks(d).Select(l => new JsonObject { ["name"] = l.Name, ["url"] = l.Url, ["notes"] = l.Notes })),
        "areas" => Canon(Objects(d["areas"]).Select(a => new JsonObject
        {
            ["name"] = Text(a, "name"), ["notes"] = Text(a, "notes"), ["floorPlan"] = a["floorPlan"] is JsonObject fp ? Text(fp, "fileId") : null,
            ["rooms"] = new JsonArray(Objects(a["rooms"]).Select(r => (JsonNode?)new JsonObject
                { ["name"] = Text(r, "name"), ["capacity"] = IntOf(r["capacity"]) ?? 0, ["notes"] = Text(r, "notes") }).ToArray()),
        })),
        "documents" => Canon(HubDocuments(d).Select(x => new JsonObject { ["name"] = x.Name, ["fileId"] = Text(x.File, "fileId") })),
        _ => null,
    };

    /// <summary>Vergleichswert eines Felds der Location in dieser Instanz.</summary>
    public static string? LocalValue(string field, Location l) => field switch
    {
        "name" => Blank(l.Name),
        "address" => Blank(l.Address),
        "description" => Blank(l.Description),
        "types" => string.Join(",", LocationHubSync.LocationTypeKeys(l.Types).OrderBy(k => k, StringComparer.Ordinal)) is { Length: > 0 } s ? s : null,
        "maxCapacity" => l.MaxCapacity?.ToString(CultureInfo.InvariantCulture),
        "coordinates" => LocationGeo.Valid(l.Latitude, l.Longitude) ? Coord(l.Latitude!.Value, l.Longitude!.Value) : null,
        "what3words" => Blank(l.What3Words),
        "mapsUrl" => Blank(l.GoogleMapsUrl),
        "links" => Canon(l.Links.OrderBy(x => x.SortOrder).ThenBy(x => x.Name).Select(x => new JsonObject { ["name"] = x.Name, ["url"] = x.Url, ["notes"] = Blank(x.Notes) })),
        "areas" => Canon(l.Areas.OrderBy(a => a.SortOrder).ThenBy(a => a.Name).Select(a => new JsonObject
        {
            ["name"] = a.Name, ["floorPlan"] = a.BackgroundImageUrl,
            ["rooms"] = new JsonArray(a.Rooms.OrderBy(r => r.SortOrder).ThenBy(r => r.Name).Select(r => (JsonNode?)new JsonObject
                { ["name"] = r.Name, ["capacity"] = r.Capacity, ["notes"] = Blank(r.Notes) }).ToArray()),
        })),
        "documents" => Canon(l.Documents.OrderBy(x => x.FileName).Select(x => new JsonObject { ["name"] = x.FileName, ["size"] = x.FileSizeBytes })),
        _ => null,
    };

    private static string? InputValue(string field, PullInput i) => field switch
    {
        "name" => Blank(i.Name),
        "address" => Blank(i.Address),
        "description" => Blank(i.Description),
        "coordinates" => LocationGeo.Valid(i.Latitude, i.Longitude) ? Coord(i.Latitude!.Value, i.Longitude!.Value) : null,
        _ => null,
    };

    private static bool SameInput(string field, string typed, string hub) => field switch
    {
        "address" => NormalizeAddress(typed) == NormalizeAddress(hub),
        "coordinates" => ParseCoord(typed) is { } a && ParseCoord(hub) is { } b && DistanceMeters(a.Lat, a.Lng, b.Lat, b.Lng) <= 25,
        _ => NormalizeName(typed) == NormalizeName(hub),
    };

    /// <summary>Lesbare Fassung für die Rückfrage (Listen als Zusammenfassung).</summary>
    public static string? Display(string field, string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        switch (field)
        {
            case "links":
                return string.Join(", ", JsonNode.Parse(value)!.AsArray().OfType<JsonObject>().Select(x => Text(x, "name") ?? Text(x, "url")));
            case "documents":
                return string.Join(", ", JsonNode.Parse(value)!.AsArray().OfType<JsonObject>().Select(x => Text(x, "name")));
            case "areas":
                var areas = JsonNode.Parse(value)!.AsArray().OfType<JsonObject>().ToList();
                return string.Join("; ", areas.Select(a =>
                {
                    var rooms = Objects(a["rooms"]).ToList();
                    var beds = rooms.Sum(r => IntOf(r["capacity"]) ?? 0);
                    var plan = Text(a, "floorPlan") != null ? " + Grundriss" : "";
                    return $"{Text(a, "name")}: {rooms.Count} Räume, {beds} Plätze{plan}";
                }));
            default:
                return value;
        }
    }

    private static void SetFromInput(string field, PullInput input, Location l)
    {
        switch (field)
        {
            case "name": if (Blank(input.Name) is { } n) l.Name = n; break;
            case "address": l.Address = Blank(input.Address); break;
            case "description": l.Description = Blank(input.Description); break;
            case "coordinates":
                if (LocationGeo.Valid(input.Latitude, input.Longitude)) { l.Latitude = Math.Round(input.Latitude!.Value, 7); l.Longitude = Math.Round(input.Longitude!.Value, 7); }
                break;
        }
    }

    private async Task SetFromHubAsync(LocationHub hub, string field, JsonObject d, Location l, Guid userId, CancellationToken ct)
    {
        switch (field)
        {
            case "name": if (Text(d, "name") is { } n) l.Name = n.Length > 200 ? n[..200] : n; break;
            case "address": l.Address = AddressOf(d); break;
            case "description": l.Description = Text(d, "description"); break;
            case "types": l.Types = TypesFromKeys(TypeKeys(d)); break;
            case "maxCapacity": l.MaxCapacity = IntOf(d["maxCapacity"]) is > 0 and var c ? c : null; break;
            case "coordinates":
                if (GeoOf(d) is { } g) { l.Latitude = g.Lat; l.Longitude = g.Lng; } else { l.Latitude = null; l.Longitude = null; }
                break;
            case "what3words": l.What3Words = What3Words.Normalize(Text(d, "what3words"), out _); break;
            case "mapsUrl": l.GoogleMapsUrl = WebUrl(Text(d, "mapsUrl")); break;
            case "links":
                foreach (var old in l.Links.ToList()) { l.Links.Remove(old); db.LocationLinks.Remove(old); }
                var order = 0;
                foreach (var x in HubLinks(d))
                {
                    var link = new LocationLink { Id = Guid.NewGuid(), LocationId = l.Id, Name = x.Name, Url = x.Url, Notes = x.Notes, SortOrder = order++ };
                    l.Links.Add(link);
                    db.LocationLinks.Add(link);   // ausdrücklich neu (vorbelegte Kennung hielte EF sonst für geändert)
                }
                break;
            case "areas": await SetAreasAsync(hub, d, l, ct); break;
            case "documents": await SetDocumentsAsync(hub, d, l, userId, ct); break;
        }
    }

    /// <summary>Areale und Räume nach Namen abgleichen (Kennungen bleiben, wo der Name gleich ist), Grundrisse neu laden.</summary>
    private async Task SetAreasAsync(LocationHub hub, JsonObject d, Location l, CancellationToken ct)
    {
        var hubAreas = Objects(d["areas"]).ToList();
        var keep = new HashSet<Guid>();
        for (var i = 0; i < hubAreas.Count; i++)
        {
            var ha = hubAreas[i];
            var name = Text(ha, "name") ?? $"Areal {i + 1}";
            var area = l.Areas.FirstOrDefault(a => !keep.Contains(a.Id) && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
            if (area == null)
            {
                area = new LocationArea { Id = Guid.NewGuid(), LocationId = l.Id, Name = name };
                l.Areas.Add(area);
                db.LocationAreas.Add(area);
            }
            keep.Add(area.Id);
            area.Name = name;
            area.SortOrder = i;

            // Grundriss
            var oldPlan = area.BackgroundImageUrl;
            string? newPlan = null;
            if (ha["floorPlan"] is JsonObject fp && await DownloadAsync(hub, fp, ct) is { } bytes)
            {
                using var stream = new MemoryStream(bytes);
                newPlan = await fileStorage.SaveImageAsync(stream, "grundriss" + Extension(fp, ".png"), "location-area-bg", ct);
            }
            var rights = newPlan != null ? ha["floorPlan"] as JsonObject : null;
            area.BackgroundImageUrl = newPlan;
            area.FloorPlanLicense = rights == null ? null : Text(rights, "license");
            area.FloorPlanAuthor = rights == null ? null : Text(rights, "author");
            area.FloorPlanAiGenerated = rights != null && Flag(rights, "aiGenerated");
            if (oldPlan != newPlan) await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, oldPlan, ct, area.Id);

            // Räume
            var hubRooms = Objects(ha["rooms"]).ToList();
            var keepRooms = new HashSet<Guid>();
            for (var j = 0; j < hubRooms.Count; j++)
            {
                var hr = hubRooms[j];
                var roomName = Text(hr, "name") ?? $"Raum {j + 1}";
                var room = area.Rooms.FirstOrDefault(r => !keepRooms.Contains(r.Id) && string.Equals(r.Name, roomName, StringComparison.OrdinalIgnoreCase));
                if (room == null)
                {
                    room = new LocationRoom { Id = Guid.NewGuid(), LocationAreaId = area.Id, Name = roomName };
                    area.Rooms.Add(room);
                    db.LocationRooms.Add(room);
                }
                keepRooms.Add(room.Id);
                room.Name = roomName;
                room.Capacity = Math.Clamp(IntOf(hr["capacity"]) ?? 0, 0, 10_000);
                room.Notes = Text(hr, "notes");
                room.SortOrder = j;
            }
            foreach (var gone in area.Rooms.Where(r => !keepRooms.Contains(r.Id)).ToList()) { area.Rooms.Remove(gone); db.LocationRooms.Remove(gone); }
        }
        foreach (var gone in l.Areas.Where(a => !keep.Contains(a.Id)).ToList())
        {
            await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, gone.BackgroundImageUrl, ct, gone.Id);
            l.Areas.Remove(gone);
            db.LocationAreas.Remove(gone);
        }
    }

    private async Task SetDocumentsAsync(LocationHub hub, JsonObject d, Location l, Guid userId, CancellationToken ct)
    {
        foreach (var old in l.Documents.ToList())
        {
            l.Documents.Remove(old);
            db.LocationDocuments.Remove(old);
            try { File.Delete(old.StoredPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var dir = Path.Combine(config["UploadsPath"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "locations", l.Id.ToString());
        foreach (var (name, file) in HubDocuments(d))
        {
            var fileName = SafeName(name, Extension(file, ""));
            if (!LocationDocumentRules.IsAllowed(fileName)) continue;
            if (await DownloadAsync(hub, file, ct) is not { } bytes) continue;
            Directory.CreateDirectory(dir);
            var stored = Path.Combine(dir, $"{Guid.NewGuid()}{Path.GetExtension(fileName)}");
            await File.WriteAllBytesAsync(stored, bytes, ct);
            var doc = new LocationDocument
            {
                Id = Guid.NewGuid(), LocationId = l.Id, FileName = fileName, StoredPath = stored,
                ContentType = LocationDocumentRules.ContentType(fileName), FileSizeBytes = bytes.Length, UploadedByUserId = userId,
                License = Text(file, "license"), Author = Text(file, "author"),
                AiGenerated = Flag(file, "aiGenerated"),
            };
            l.Documents.Add(doc);
            db.LocationDocuments.Add(doc);
        }
    }

    /// <summary>Datei vom Hub laden. Der Schlüssel geht nur an den Hub selbst: Adressen auf anderen Servern werden nicht geladen.</summary>
    private async Task<byte[]?> DownloadAsync(LocationHub hub, JsonObject file, CancellationToken ct)
    {
        var url = Text(file, "url");
        var prefix = LocationHubSync.Url(hub, "");
        if (url == null || !url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || url.Contains("..")) return null;
        try
        {
            using var response = await sync.Send(hub, HttpMethod.Get, url[prefix.Length..], null, ct);
            if (!response.IsSuccessStatusCode) return null;
            if (response.Content.Headers.ContentLength is > 20 * 1024 * 1024) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return bytes.Length is > 0 and <= 20 * 1024 * 1024 ? bytes : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logger.LogInformation("Location-Hub {Hub}: Datei {Url} nicht geladen: {Error}", hub.BaseUrl, url, e.Message);
            return null;
        }
    }

    // ── Hilfen ───────────────────────────────────────────────────────────────

    public static string? Text(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    private static bool Flag(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static int? IntOf(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<int>(out var i) ? i : v.TryGetValue<double>(out var d) && double.IsFinite(d) ? (int)Math.Round(d) : null
        : null;

    private static double? DoubleOf(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    private static IEnumerable<JsonObject> Objects(JsonNode? n) => (n as JsonArray)?.OfType<JsonObject>() ?? [];

    /// <summary>Adresse als Freitext; fehlt sie, aus den Adressteilen.</summary>
    public static string? AddressOf(JsonObject d)
    {
        if (Text(d, "address") is { } a) return a;
        var city = string.Join(' ', new[] { Text(d, "postalCode"), Text(d, "city") }.Where(x => x != null));
        var parts = new[] { Text(d, "street"), city.Length > 0 ? city : null }.Where(x => x != null).ToList();
        return parts.Count > 0 ? string.Join(", ", parts) : null;
    }

    public static (double Lat, double Lng)? GeoOf(JsonObject d)
    {
        var lat = DoubleOf(d["lat"]);
        var lng = DoubleOf(d["lng"]);
        return LocationGeo.Valid(lat, lng) ? (Math.Round(lat!.Value, 7), Math.Round(lng!.Value, 7)) : null;
    }

    private static string Coord(double lat, double lng) =>
        $"{lat.ToString("0.######", CultureInfo.InvariantCulture)}, {lng.ToString("0.######", CultureInfo.InvariantCulture)}";

    private static (double Lat, double Lng)? ParseCoord(string s)
    {
        var p = s.Split(',');
        return p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
               && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ? (a, b) : null;
    }

    private static List<string> TypeKeys(JsonObject d) =>
        (d["locationTypes"] as JsonArray)?.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null)
            .Where(s => s != null).Select(s => s!).Distinct().ToList() ?? [];

    /// <summary>Schlüssel des Hubs → Bitmaske (umgekehrt zu LocationHubSync.LocationTypeKeys); unbekannte Arten gelten als Sonstiges.</summary>
    public static LocationType TypesFromKeys(IEnumerable<string> keys)
    {
        var t = LocationType.None;
        foreach (var k in keys)
            t |= k switch
            {
                "castle" => LocationType.Burg,
                "hostel" => LocationType.Herberge,
                "campsite" => LocationType.Zeltplatz,
                "cabin_village" => LocationType.Hüttendorf,
                _ => LocationType.Sonstiges,
            };
        return t;
    }

    private static string? WebUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? url!.Trim() : null;

    private sealed record HubLink(string Name, string Url, string? Notes);

    /// <summary>Links des Hubs plus Website und Buchungsseite als eigene Links (ohne Doppelte).</summary>
    private static List<HubLink> HubLinks(JsonObject d)
    {
        var list = new List<HubLink>();
        void Add(string? name, string? url, string? notes)
        {
            if (WebUrl(url) is not { } u || list.Any(x => string.Equals(x.Url, u, StringComparison.OrdinalIgnoreCase))) return;
            var n = string.IsNullOrWhiteSpace(name) ? u : name.Trim();
            list.Add(new HubLink(n.Length > 200 ? n[..200] : n, u, notes));
        }
        Add("Website", Text(d, "url"), null);
        Add("Buchung", Text(d, "bookingUrl"), null);
        foreach (var x in Objects(d["links"])) Add(Text(x, "name"), Text(x, "url"), Text(x, "notes"));
        return list;
    }

    /// <summary>Dokumente und Fotos des Hubs, die eine Datei haben.</summary>
    private static List<(string Name, JsonObject File)> HubDocuments(JsonObject d) =>
        Objects(d["documents"]).Concat(Objects(d["images"]))
            .Where(f => Text(f, "fileId") != null)
            .Select(f => (Text(f, "name") ?? Text(f, "caption") ?? "Datei", f))
            .ToList();

    private static string Extension(JsonObject file, string fallback)
    {
        var fromUrl = Path.GetExtension(new Uri(Text(file, "url") ?? "https://x/a", UriKind.Absolute).AbsolutePath);
        if (!string.IsNullOrEmpty(fromUrl)) return fromUrl.ToLowerInvariant();
        return Text(file, "contentType") switch
        {
            "application/pdf" => ".pdf",
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            _ => fallback,
        };
    }

    private static string SafeName(string name, string ext)
    {
        var clean = new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')').ToArray()).Trim();
        if (clean.Length == 0) clean = "Datei";
        if (ext.Length > 0 && !clean.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) clean += ext;
        return clean.Length > 150 ? clean[^150..] : clean;
    }

    private static string? Canon(IEnumerable<JsonObject> items)
    {
        var arr = new JsonArray(items.Select(i => (JsonNode?)i).ToArray());
        return arr.Count == 0 ? null : arr.ToJsonString();
    }

    /// <summary>Stand beim letzten Ziehen: Werte je Feld vom Hub und wie sie danach hier gespeichert waren.</summary>
    private sealed record Snapshot(Dictionary<string, string?> Hub, Dictionary<string, string?> Local)
    {
        public static Snapshot Read(string? json)
        {
            try
            {
                var o = string.IsNullOrEmpty(json) ? null : JsonNode.Parse(json) as JsonObject;
                return new Snapshot(Map(o?["hub"]), Map(o?["local"]));
            }
            catch (JsonException) { return new Snapshot([], []); }

            static Dictionary<string, string?> Map(JsonNode? n) =>
                (n as JsonObject)?.ToDictionary(kv => kv.Key, kv => kv.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null) ?? [];
        }

        public static string Write(Dictionary<string, string?> hub, Dictionary<string, string?> local)
        {
            JsonObject Obj(Dictionary<string, string?> m) => new(m.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)(kv.Value == null ? null : JsonValue.Create(kv.Value)))));
            return new JsonObject { ["hub"] = Obj(hub), ["local"] = Obj(local) }.ToJsonString();
        }
    }
}
