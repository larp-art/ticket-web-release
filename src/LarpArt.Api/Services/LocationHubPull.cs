using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using LarpArt.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LarpArt.Api.Services;

/// <summary>Ein Datensatz des Hubs (Datentyp locations), wie ihn <c>v1/datasets/locations/records</c> liefert.</summary>
public sealed record HubItem(Guid RecordId, string? Uri, long Revision, string Status, Guid? MergedInto, DateTime? UpdatedAt, string? Source, JsonObject Data)
{
    /// <summary>Erweiterte Fassung (status "variant"): der Datensatz, zu dem sie gehört.</summary>
    public Guid? VariantOf { get; init; }
    /// <summary>Inhaltsversion beim Hub.</summary>
    public int Version { get; init; }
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

/// <summary>Beim Ziehen nicht übernommene Datei. "download": nicht geladen, das ganze Feld bleibt beim alten Stand und kommt beim
/// nächsten Abgleich wieder. "format": hier nicht nutzbar (z.B. PDF als Grundriss), nur diese Datei fehlt.</summary>
public sealed record PullIssue(string Field, string Name, string Reason)
{
    public const string Download = "download";
    public const string Format = "format";
}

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
                if (await sync.HandleAuthErrorAsync(hub, response, json, ct)) return (null, hub.LastError ?? L.T("locationhub.error.noAccess"));
                if (!response.IsSuccessStatusCode) return (null, L.T("locationhub.error.namedResponds", ("hub", hub.Name), ("status", (int)response.StatusCode), ("error", LocationHubSync.ErrorText(json))));
                foreach (var r in json?["records"]?.AsArray() ?? [])
                    if (Parse(r) is { Status: "active" } item) items.Add(item);
                var next = json?["nextSince"]?.GetValue<long>() ?? since;
                if (json?["hasMore"]?.GetValue<bool>() != true || next <= since) break;
                since = next;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return (null, L.T("locationhub.error.namedUnreachable", ("hub", hub.Name), ("error", e.Message)));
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
                if (await sync.HandleAuthErrorAsync(hub, response, json, ct)) return (null, hub.LastError ?? L.T("locationhub.error.noAccess"));
                if (response.StatusCode == HttpStatusCode.NotFound) return (null, L.T("locationhub.pull.notFoundAtHub", ("hub", hub.Name)));
                if (!response.IsSuccessStatusCode) return (null, L.T("locationhub.error.namedResponds", ("hub", hub.Name), ("status", (int)response.StatusCode), ("error", LocationHubSync.ErrorText(json))));
                var item = Parse(json);
                if (item == null) return (null, L.T("locationhub.pull.unexpectedResponse", ("hub", hub.Name)));
                if (item.Status == "merged" && item.MergedInto is { } target) { recordId = target; continue; }
                // Erweiterte Fassungen sind eigene Datensätze neben ihrem Original und einzeln abrufbar
                if (item.Status is not ("active" or "variant")) return (null, L.T("locationhub.pull.removedAtHub", ("hub", hub.Name)));
                return (item, null);
            }
            return (null, L.T("locationhub.pull.tooManyRedirects", ("hub", hub.Name)));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return (null, L.T("locationhub.error.namedUnreachable", ("hub", hub.Name), ("error", e.Message)));
        }
    }

    private async Task<string?> AccessErrorAsync(LocationHub hub, CancellationToken ct)
    {
        if (!hub.Enabled) return L.T("locationhub.access.disabled", ("hub", hub.Name));
        if (sync.ApiKeyOf(hub) == null) return L.T("locationhub.access.noKey", ("hub", hub.Name));
        if (await sync.EnsureAccessAsync(hub, ct, force: hub.Status != LocationHubStatus.Active)) return null;
        return hub.Status == LocationHubStatus.Pending
            ? L.T("locationhub.access.keyPending", ("hub", hub.Name))
            : hub.LastError ?? L.T("locationhub.access.none", ("hub", hub.Name));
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
        return new HubItem(id, Text(o, "uri"), revision, status, mergedInto, updated, Text(o, "source"), (JsonObject)data.DeepClone())
        {
            VariantOf = Guid.TryParse(Text(o, "variantOf"), out var v) ? v : null,
            Version = o["version"] is JsonValue vv && vv.TryGetValue<int>(out var version) ? version : 0,
        };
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
    public List<FieldPlan> Plan(HubItem item, Location? target, PullInput? input, bool eventProtected)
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
            // Im Hub unverändert, oder er hat jetzt genau das, was hier steht: nichts zu tun
            if (hub == snap.Hub.GetValueOrDefault(f) || hub == LocalValue(f, target)) continue;
            var local = LocalState(f, target, snap);
            // Seit der letzten Übernahme dieses Felds hier geändert, eigene Fassung behalten oder unklar (siehe Snapshot);
            // bei einfachen Feldern auch, wenn der Wert des Hubs hier nicht genau so speicherbar war
            var localChanged = local != snap.Local.GetValueOrDefault(f)
                               || (!StructuralFields.Contains(f) && snap.Local.GetValueOrDefault(f) != snap.Hub.GetValueOrDefault(f));
            plan.Add(new FieldPlan(f, localChanged || eventProtected ? "conflict" : "take", Display(f, hub), Display(f, local)));
        }
        return plan;
    }

    /// <summary>Zieht den Datensatz: legt eine neue Location an (target null) oder aktualisiert die gezogene. choices: je Konfliktfeld
    /// "hub" oder "local"; fehlt eine Entscheidung, bleibt es wie hier (bzw. wie eingegeben) und die Frage offen.
    /// Erst lädt es alle Dateien, dann ersetzt es. Fehlt davon eine, bleibt das Feld samt gemerktem Stand beim alten, der
    /// nächste Abgleich bietet es wieder an (<see cref="PullIssue"/>). Alte Dateien löscht es erst nach dem Speichern.</summary>
    public async Task<(Location Location, List<PullIssue> Issues)> ApplyAsync(LocationHub hub, HubItem item, Location? target, PullInput? input,
        IReadOnlyDictionary<string, string>? choices, bool eventProtected, Guid userId, CancellationToken ct)
    {
        var plan = Plan(item, target, input, eventProtected);
        var take = plan.Where(p => p.Action == "take" || choices?.GetValueOrDefault(p.Field) == "hub").Select(p => p.Field).ToList();
        var keep = plan.Select(p => p.Field).Where(f => !take.Contains(f) && choices?.GetValueOrDefault(f) == "local").ToList();
        var location = target ?? new Location
        {
            Id = Guid.NewGuid(), Name = item.Name.Length > 0 ? item.Name : input?.Name?.Trim() ?? L.In(Languages.Default, "locationhub.defaults.locationName"),
            CreatedByUserId = userId == Guid.Empty ? null : userId,
        };
        var files = new PullFiles();
        try
        {
            if (take.Contains("areas")) await LoadPlansAsync(hub, item.Data, files, ct);
            if (take.Contains("documents")) await LoadDocumentsAsync(hub, item.Data, location.Id, userId, files, ct);
            var failed = files.Issues.Where(i => i.Reason == PullIssue.Download).Select(i => i.Field).ToHashSet();

            if (target == null) db.Locations.Add(location);
            location.HubPushDisabled = true;   // Gezogenes nie zurückpushen; Änderungen meldet die Orga beim Hub

            // Neu: zuerst die Eingaben, der Hub ergänzt bzw. ersetzt sie dort, wo die Orga "Larp-Locations" gewählt hat
            if (target == null && input != null)
                foreach (var f in InputFields) SetFromInput(f, input, location);
            take.RemoveAll(failed.Contains);
            foreach (var f in take) SetFromHub(f, item.Data, location, files);
            if (string.IsNullOrWhiteSpace(location.Name)) location.Name = item.Name.Length > 0 ? item.Name : L.In(Languages.Default, "locationhub.defaults.locationName");

            location.PulledFromHubId = hub.Id;
            location.PulledRecordId = item.RecordId;
            location.PulledRecordUri = item.Uri;
            // Der Stand des Datensatzes gilt erst, wenn kein Feld offen ist (Datei fehlt oder nicht entschieden)
            var complete = plan.All(p => take.Contains(p.Field) || keep.Contains(p.Field));
            if (complete) location.PulledRevision = item.Revision;
            // Bleibt etwas offen, ist es weiter eine Neuerung beim Hub
            location.HubUpdateRevision = complete ? null : item.Revision;
            location.HubCheckedAt = DateTime.UtcNow;
            location.PulledAt = DateTime.UtcNow;
            location.UpdatedAt = DateTime.UtcNow;
            // Nur Übernommenes, Entschiedenes und auf beiden Seiten Gleiches neu merken. Alle anderen Felder behalten ihren Stand,
            // sonst gälten eigene Änderungen dort als abgeglichen und die nächste Änderung des Hubs überschriebe sie.
            var snap = Snapshot.Read(location.PulledSnapshotJson);
            foreach (var f in Fields)
            {
                var hubValue = HubValue(f, item.Data);
                if (take.Contains(f) || hubValue == LocalValue(f, location))
                {
                    var contents = new Dictionary<string, string?>();
                    (snap.Hub[f], snap.Local[f]) = (hubValue, LocalState(f, location, snap, contents));
                    snap.Files[f] = contents;
                }
                else if (keep.Contains(f))
                {
                    (snap.Hub[f], snap.Local[f]) = (hubValue, Snapshot.OwnVersion);
                    snap.Files.Remove(f);
                }
            }
            location.PulledSnapshotJson = snap.Write();
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            DiscardPlans(files);
            DiscardDocuments(files);
            throw;
        }

        // Gespeichert: erst jetzt die ersetzten Dateien löschen (ohne Abbruch, sonst blieben sie liegen)
        foreach (var path in files.OldDocuments) DeleteFile(path);
        foreach (var url in files.OldPlans) await FloorPlanFiles.DeleteIfUnusedAsync(db, fileStorage, url, CancellationToken.None);
        cache.Remove("location-hub-catalog:" + hub.Id);
        return (location, files.Issues);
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

    /// <summary>Vergleichswert eines Felds der Location in dieser Instanz: alles, was die Orga hier ändern kann und eine Übernahme
    /// ersetzt. Bei Arealen, Räumen und Dokumenten zählt die Reihenfolge nicht. content (Kennung, Speicherort) liefert den
    /// Fingerabdruck einer Datei, siehe <see cref="LocalState"/>; ohne zählt der Inhalt nicht.</summary>
    public static string? LocalValue(string field, Location l, Func<string, string, string>? content = null) => field switch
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
        "areas" => Canon(Sorted(l.Areas.Select(a =>
        {
            var area = new JsonObject
            {
                ["name"] = a.Name,
                ["rooms"] = new JsonArray(Sorted(a.Rooms.Select(r => new JsonObject
                    { ["name"] = r.Name, ["capacity"] = r.Capacity, ["notes"] = Blank(r.Notes) })).ToArray<JsonNode?>()),
            };
            if (Blank(a.BackgroundImageUrl) is not { } url) return area;
            area["floorPlan"] = content?.Invoke(url, url) ?? "?";
            return Rights(area, a.FloorPlanLicense, a.FloorPlanAuthor, a.FloorPlanAiGenerated);
        }))),
        "documents" => Canon(Sorted(l.Documents.Select(x => Rights(
            new JsonObject { ["name"] = x.FileName, ["content"] = content?.Invoke(x.Id.ToString(), x.StoredPath) ?? "?" },
            x.License, x.Author, x.AiGenerated)))),
        _ => null,
    };

    private static JsonObject Rights(JsonObject o, string? license, string? author, bool ai)
    {
        (o["license"], o["author"], o["ai"]) = (Blank(license), Blank(author), ai);
        return o;
    }

    private static IEnumerable<JsonObject> Sorted(IEnumerable<JsonObject> items) => items.OrderBy(o => o.ToJsonString(), StringComparer.Ordinal);

    /// <summary>Wie <see cref="LocalValue"/>, bei Dokumenten und Arealen mit Fingerabdruck der Dateien. Kennt der gemerkte Stand
    /// eine Datei (Kennung des Dokuments bzw. Adresse des Grundrisses, neue Dateien bekommen immer neue), liest es sie nicht.
    /// contents = Stand wird neu gemerkt: alle Fingerabdrücke vollständig bilden und dort eintragen.</summary>
    private string? LocalState(string field, Location l, Snapshot snap, Dictionary<string, string?>? contents = null)
    {
        var known = snap.Files.GetValueOrDefault(field) ?? [];
        return LocalValue(field, l, (key, file) =>
        {
            var content = known.GetValueOrDefault(key)
                          ?? Fingerprint(field == "areas" ? sync.UploadPath(file) : file, contents == null ? known.Values : null)
                          ?? "?" + key;   // nicht lesbar: gleicht keiner anderen Datei
            if (contents != null) contents[key] = content;
            return content;
        });
    }

    /// <summary>Größe und SHA-256 einer Datei, null = nicht lesbar. Hat keine der bekannten (known) dieselbe Größe, reicht die
    /// Größe als Unterschied. Gelesenes bleibt im Zwischenspeicher, gespeicherte Dateien ändern sich nicht.</summary>
    private string? Fingerprint(string? path, IReadOnlyCollection<string?>? known)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return null;
            var key = "location-file:" + path;
            if (cache.TryGetValue(key, out string? cached)) return cached;
            var size = new FileInfo(path).Length + ":";
            if (known != null && !known.Any(k => k != null && k.StartsWith(size, StringComparison.Ordinal))) return size;
            using var stream = File.OpenRead(path);
            return cache.Set(key, size + Convert.ToHexStringLower(SHA256.HashData(stream)), new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromHours(1) });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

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
                    return L.T(Text(a, "floorPlan") != null ? "locationhub.display.areaSummaryWithPlan" : "locationhub.display.areaSummary",
                        ("name", Text(a, "name")), ("rooms", rooms.Count), ("beds", beds));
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

    private void SetFromHub(string field, JsonObject d, Location l, PullFiles files)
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
            case "areas": SetAreas(d, l, files); break;
            case "documents": SetDocuments(l, files); break;
        }
    }

    /// <summary>Areale und Räume nach Namen abgleichen (Kennungen bleiben, wo der Name gleich ist), geladene Grundrisse einsetzen.</summary>
    private void SetAreas(JsonObject d, Location l, PullFiles files)
    {
        var hubAreas = Objects(d["areas"]).ToList();
        var keep = new HashSet<Guid>();
        for (var i = 0; i < hubAreas.Count; i++)
        {
            var ha = hubAreas[i];
            var name = Text(ha, "name") ?? L.In(Languages.Default, "locationhub.defaults.areaName", ("number", i + 1));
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

            // Grundriss: der geladene. Ohne Verweis im Hub keiner mehr, bei nicht nutzbarem Format bleibt der bisherige.
            var rights = PlanRef(ha);
            var newPlan = files.NewPlans.GetValueOrDefault(i);
            // Eigene Location: ein Grundriss ohne Rechteangaben ging nie an den Hub, sein Fehlen dort heißt nicht "gelöscht"
            var keepOwnPlan = files.KeepUnshared && newPlan == null && area.BackgroundImageUrl != null
                              && !LocationFileRights.Shareable(area.FloorPlanLicense, area.FloorPlanAuthor, area.FloorPlanAiGenerated);
            if ((newPlan != null || rights == null) && !keepOwnPlan)
            {
                if (area.BackgroundImageUrl is { } oldPlan) files.OldPlans.Add(oldPlan);
                area.BackgroundImageUrl = newPlan;
                area.FloorPlanLicense = rights == null ? null : Text(rights, "license");
                area.FloorPlanAuthor = rights == null ? null : Text(rights, "author");
                area.FloorPlanAiGenerated = rights != null && Flag(rights, "aiGenerated");
            }

            // Räume
            var hubRooms = Objects(ha["rooms"]).ToList();
            var keepRooms = new HashSet<Guid>();
            for (var j = 0; j < hubRooms.Count; j++)
            {
                var hr = hubRooms[j];
                var roomName = Text(hr, "name") ?? L.In(Languages.Default, "locationhub.defaults.roomName", ("number", j + 1));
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
            if (gone.BackgroundImageUrl is { } oldPlan) files.OldPlans.Add(oldPlan);
            l.Areas.Remove(gone);
            db.LocationAreas.Remove(gone);
        }
    }

    private void SetDocuments(Location l, PullFiles files)
    {
        foreach (var old in l.Documents.ToList())
        {
            // Eigene Location: Dokumente, die nie an den Hub gingen (Dateityp oder fehlende Rechteangaben), bleiben
            if (files.KeepUnshared && !WasShared(old)) continue;
            files.OldDocuments.Add(old.StoredPath);
            l.Documents.Remove(old);
            db.LocationDocuments.Remove(old);
        }
        foreach (var doc in files.NewDocuments)
        {
            l.Documents.Add(doc);
            db.LocationDocuments.Add(doc);
        }
    }

    // ── Dateien ──────────────────────────────────────────────────────────────

    /// <summary>Dateien einer Übernahme: neu geladene (liegen schon auf der Platte, ungenutzt bis zum Speichern) und ersetzte.</summary>
    private sealed class PullFiles
    {
        public readonly List<LocationDocument> NewDocuments = [];
        /// <summary>Adresse des neuen Grundrisses je Areal (Position im Datensatz).</summary>
        public readonly Dictionary<int, string> NewPlans = [];
        public readonly List<string> OldDocuments = [];
        public readonly List<string> OldPlans = [];
        public readonly List<PullIssue> Issues = [];
        /// <summary>Übernahme in eine eigene Location: Was nie an den Hub ging, kann dort nicht fehlen und bleibt hier stehen.</summary>
        public bool KeepUnshared;
    }

    /// <summary>Ging dieses Dokument an den Hub? Nur erlaubte Dateitypen mit Lizenz und Urheber (oder KI-Kennzeichen).</summary>
    public static bool WasShared(LocationDocument d) =>
        LocationHubSync.HubFileTypes.Contains(Path.GetExtension(d.FileName).ToLowerInvariant()) && LocationFileRights.Shareable(d.License, d.Author, d.AiGenerated);

    /// <summary>Grundriss eines Areals im Hub; null = dort keiner (mehr).</summary>
    private static JsonObject? PlanRef(JsonObject area) =>
        area["floorPlan"] is JsonObject fp && (Text(fp, "fileId") ?? Text(fp, "url")) != null ? fp : null;

    /// <summary>Lädt alle Grundrisse. Fehlt einer, behält es keinen davon und meldet das Feld.</summary>
    private async Task LoadPlansAsync(LocationHub hub, JsonObject d, PullFiles files, CancellationToken ct)
    {
        var index = -1;
        foreach (var area in Objects(d["areas"]))
        {
            index++;
            if (PlanRef(area) is not { } file) continue;
            var name = Text(area, "name") ?? L.In(Languages.Default, "locationhub.defaults.areaName", ("number", index + 1));
            var ext = Extension(file, ".png");
            if (ext is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".webp"))
            {
                files.Issues.Add(new PullIssue("areas", name, PullIssue.Format));
                continue;
            }
            if (await DownloadAsync(hub, file, ct) is { } bytes && await SavePlanAsync(bytes, ext, ct) is { } url)
            {
                files.NewPlans[index] = url;
                continue;
            }
            DiscardPlans(files);
            files.Issues.RemoveAll(i => i.Field == "areas");
            files.Issues.Add(new PullIssue("areas", name, PullIssue.Download));
            return;
        }
    }

    /// <summary>Speichert einen Grundriss; null, wenn der Hub statt eines Bilds etwas anderes geschickt hat.</summary>
    private async Task<string?> SavePlanAsync(byte[] bytes, string ext, CancellationToken ct)
    {
        using var stream = new MemoryStream(bytes);
        try { return await fileStorage.SaveImageAsync(stream, "grundriss" + ext, "location-area-bg", ct); }
        catch (InvalidImageException) { return null; }
    }

    /// <summary>Lädt alle Dokumente. Fehlt eins, behält es keins davon und meldet das Feld.</summary>
    private async Task LoadDocumentsAsync(LocationHub hub, JsonObject d, Guid locationId, Guid userId, PullFiles files, CancellationToken ct)
    {
        var dir = Path.Combine(config["UploadsPath"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "locations", locationId.ToString());
        foreach (var (name, file) in HubDocuments(d))
        {
            var fileName = SafeName(name, Extension(file, ""));
            if (!LocationDocumentRules.IsAllowed(fileName))
            {
                files.Issues.Add(new PullIssue("documents", name, PullIssue.Format));
                continue;
            }
            if (await DownloadAsync(hub, file, ct) is not { } bytes)
            {
                DiscardDocuments(files);
                files.Issues.RemoveAll(i => i.Field == "documents");
                files.Issues.Add(new PullIssue("documents", name, PullIssue.Download));
                return;
            }
            Directory.CreateDirectory(dir);
            var stored = Path.Combine(dir, $"{Guid.NewGuid()}{Path.GetExtension(fileName)}");
            files.NewDocuments.Add(new LocationDocument
            {
                Id = Guid.NewGuid(), LocationId = locationId, FileName = fileName, StoredPath = stored,
                ContentType = LocationDocumentRules.ContentType(fileName), FileSizeBytes = bytes.Length, UploadedByUserId = userId,
                License = Text(file, "license"), Author = Text(file, "author"),
                AiGenerated = Flag(file, "aiGenerated"),
            });
            await File.WriteAllBytesAsync(stored, bytes, ct);
        }
    }

    private void DiscardPlans(PullFiles files)
    {
        foreach (var url in files.NewPlans.Values) fileStorage.TryDelete(url);
        files.NewPlans.Clear();
    }

    private static void DiscardDocuments(PullFiles files)
    {
        foreach (var doc in files.NewDocuments) DeleteFile(doc.StoredPath);
        files.NewDocuments.Clear();
    }

    private static void DeleteFile(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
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
        Add(L.In(Languages.Default, "locationhub.defaults.linkWebsite"), Text(d, "url"), null);
        Add(L.In(Languages.Default, "locationhub.defaults.linkBooking"), Text(d, "bookingUrl"), null);
        foreach (var x in Objects(d["links"])) Add(Text(x, "name"), Text(x, "url"), Text(x, "notes"));
        return list;
    }

    /// <summary>Dokumente und Fotos des Hubs, die eine Datei haben.</summary>
    private static List<(string Name, JsonObject File)> HubDocuments(JsonObject d) =>
        Objects(d["documents"]).Concat(Objects(d["images"]))
            .Where(f => Text(f, "fileId") != null)
            .Select(f => (Text(f, "name") ?? Text(f, "caption") ?? L.In(Languages.Default, "locationhub.defaults.fileName"), f))
            .ToList();

    private static string Extension(JsonObject file, string fallback)
    {
        var fromUrl = Uri.TryCreate(Text(file, "url"), UriKind.Absolute, out var url) ? Path.GetExtension(url.AbsolutePath) : null;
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
        if (clean.Length == 0) clean = L.In(Languages.Default, "locationhub.defaults.fileName");
        if (ext.Length > 0 && !clean.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) clean += ext;
        return clean.Length > 150 ? clean[^150..] : clean;
    }

    private static string? Canon(IEnumerable<JsonObject> items)
    {
        var arr = new JsonArray(items.Select(i => (JsonNode?)i).ToArray());
        return arr.Count == 0 ? null : arr.ToJsonString();
    }

    /// <summary>Gemerkter Stand je Feld. Hub: zuletzt übernommener oder entschiedener Wert des Hubs. Local: wie er bei der letzten
    /// Übernahme dieses Felds hier gespeichert wurde (weicht das Feld davon ab, ist es hier geändert).
    /// Bis Version 1 (ohne "v") schrieb jede Übernahme bei allen Feldern das gerade hier Gespeicherte nach Local. Eigene Änderungen
    /// sind darin nicht mehr zu erkennen, außer beide Werte sind gleich. Alle anderen gelten deshalb als eigene Fassung: Ändert der
    /// Hub so ein Feld, fragt es einmal nach, danach stimmt der Stand wieder. Frühere Versionen lesen auch den neuen Stand.
    /// Files: Fingerabdruck der Dateien je Feld zu ihrer Kennung bzw. Adresse (documents und areas).</summary>
    private sealed record Snapshot(Dictionary<string, string?> Hub, Dictionary<string, string?> Local, Dictionary<string, Dictionary<string, string?>> Files)
    {
        /// <summary>Statt des Werts in Local: eigene Fassung behalten oder unklar, vor dem Ersetzen also fragen. Gleicht wegen des
        /// Leerzeichens am Anfang nie einem echten Wert, auch nicht in früheren Versionen.</summary>
        public const string OwnVersion = " own";
        private const int Version = 2;

        public static Snapshot Read(string? json)
        {
            try
            {
                var o = string.IsNullOrEmpty(json) ? null : JsonNode.Parse(json) as JsonObject;
                var snap = new Snapshot(Map(o?["hub"]), Map(o?["local"]),
                    (o?["files"] as JsonObject)?.ToDictionary(kv => kv.Key, kv => Map(kv.Value)) ?? []);
                if (o?["v"] is not JsonValue v || !v.TryGetValue<int>(out var version) || version < Version)
                    foreach (var f in Fields)
                        if (snap.Local.GetValueOrDefault(f) != snap.Hub.GetValueOrDefault(f)) snap.Local[f] = OwnVersion;
                return snap;
            }
            catch (JsonException) { return new Snapshot([], [], []); }

            static Dictionary<string, string?> Map(JsonNode? n) =>
                (n as JsonObject)?.ToDictionary(kv => kv.Key, kv => kv.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null) ?? [];
        }

        public string Write()
        {
            JsonObject Obj(Dictionary<string, string?> m) => new(m.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)(kv.Value == null ? null : JsonValue.Create(kv.Value)))));
            var files = new JsonObject(Files.Where(f => f.Value.Count > 0).Select(f => KeyValuePair.Create(f.Key, (JsonNode?)Obj(f.Value))));
            return new JsonObject { ["v"] = Version, ["hub"] = Obj(Hub), ["local"] = Obj(Local), ["files"] = files }.ToJsonString();
        }
    }
}
