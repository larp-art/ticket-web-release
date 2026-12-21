using System.Security.Claims;
using System.Text.Json.Nodes;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Location-Hubs (Standard larp-locations.eu): Einstellungen mit API-Schlüssel (nur Admin), Stand je Location, Pushen (eine oder
/// mehrere) und Ziehen (alle, eine aus der Liste, Abgleich beim Anlegen). Gepusht wird im Hintergrund (<see cref="LocationHubWorker"/>).
/// Einen Austausch zwischen Ticket-Instanzen gibt es nicht mehr: Locations laufen nur über Hubs.
/// </summary>
[ApiController]
public class LocationHubsController(AppDbContext db, LocationHubSync sync, LocationHubPull pull, LocationHubSignal signal, IConfiguration config) : ControllerBase
{
    private bool AllowHttp => config.GetValue("LocationHubs:AllowPrivateNetworks", false);

    // ── Einstellungen ────────────────────────────────────────────────────────

    [HttpGet("api/location-hubs")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        await sync.EnsureDefaultHubAsync(ct);
        var hubs = await db.LocationHubs.AsNoTracking().OrderBy(h => h.CreatedAt).ToListAsync(ct);
        var active = db.Locations.Where(l => !l.HubPushDisabled && l.PulledRecordId == null).Select(l => l.Id);
        var stats = await db.LocationHubLinks.AsNoTracking().GroupBy(l => l.HubId).Select(g => new
        {
            HubId = g.Key,
            InHub = g.Count(l => l.HubRecordId != null && !l.Withdraw && l.HubStatus != "deleted" && active.Contains(l.LocationId)),
            Queued = g.Count(l => l.Dirty || l.Withdraw),
            Errors = g.Count(l => l.LastError != null),
        }).ToListAsync(ct);
        var locations = await db.Locations.CountAsync(l => !l.HubPushDisabled && l.PulledRecordId == null, ct);
        var pulled = await db.Locations.Where(l => l.PulledFromHubId != null).GroupBy(l => l.PulledFromHubId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return Ok(hubs.Select(h =>
        {
            var s = stats.FirstOrDefault(x => x.HubId == h.Id);
            return new
            {
                h.Id, h.Name, h.BaseUrl, h.Enabled, h.AutoPush, h.Status, h.LastError, h.LastContactAt, h.CreatedAt,
                keySource = sync.KeySource(h), keyHint = sync.KeyHint(h),
                inHub = s?.InHub ?? 0, queued = s?.Queued ?? 0, errors = s?.Errors ?? 0, locations,
                pulled = pulled.FirstOrDefault(p => p.Key == h.Id)?.Count ?? 0,
                directoryUrl = $"{h.BaseUrl.TrimEnd('/')}/api/exchange-hub/directory/locations",
            };
        }));
    }

    [HttpPost("api/location-hubs")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(HubRequest req, CancellationToken ct)
    {
        var (url, keyFromUrl, error) = LocationHubSync.ParseAddress(req.BaseUrl, AllowHttp);
        if (error != null) return BadRequest(new { error });
        if (await db.LocationHubs.AnyAsync(h => h.BaseUrl == url, ct)) return Conflict(new { error = L.T("locationhub.hub.alreadyConnected") });
        var key = Blank(req.ApiKey) ?? keyFromUrl;
        if (key != null && LocationHubSync.CheckKeyFormat(key) is { } keyError) return BadRequest(new { error = keyError });
        var name = (req.Name ?? "").Trim();
        var hub = new LocationHub
        {
            Id = Guid.NewGuid(),
            Name = name.Length is > 0 and <= 100 ? name : new Uri(url!).Host,
            BaseUrl = url!,
            AutoPush = req.AutoPush ?? true,
            Enabled = req.Enabled ?? true,
        };
        db.LocationHubs.Add(hub);
        await db.SaveChangesAsync(ct);
        if (key != null) await sync.SetApiKeyAsync(hub, key, ct);
        return Ok(new { hub.Id, hub.Status, hub.LastError });
    }

    [HttpPut("api/location-hubs/{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid id, HubRequest req, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (hub == null) return NotFound();
        if (req.Name != null)
        {
            var name = req.Name.Trim();
            if (name.Length is 0 or > 100) return BadRequest(new { error = L.T("locationhub.hub.nameLength") });
            hub.Name = name;
        }
        string? keyFromUrl = null;
        if (req.BaseUrl != null)
        {
            var (url, k, error) = LocationHubSync.ParseAddress(req.BaseUrl, AllowHttp);
            if (error != null) return BadRequest(new { error });
            if (k != null && LocationHubSync.CheckKeyFormat(k) is { } keyError) return BadRequest(new { error = keyError });
            keyFromUrl = k;
            if (url != hub.BaseUrl)
            {
                // Anderer Hub: Zugang und Stand gelten dort nicht
                if (await db.LocationHubs.AnyAsync(h => h.BaseUrl == url && h.Id != id, ct)) return Conflict(new { error = L.T("locationhub.hub.alreadyConnected") });
                hub.BaseUrl = url!;
                hub.ApiKeyProtected = null;
                hub.Status = LocationHubStatus.New;
                hub.LastError = null;
                await db.LocationHubLinks.Where(l => l.HubId == id).ExecuteDeleteAsync(ct);
            }
        }
        if (req.Enabled is { } enabled) hub.Enabled = enabled;
        if (req.AutoPush is { } auto) hub.AutoPush = auto;
        await db.SaveChangesAsync(ct);
        if (keyFromUrl != null) await sync.SetApiKeyAsync(hub, keyFromUrl, ct);
        return Ok(new { hub.Status, hub.LastError });
    }

    /// <summary>Hub entfernen. Beim Hub bleibt alles liegen; dort zieht man Locations über den Hub-Admin zurück.</summary>
    [HttpDelete("api/location-hubs/{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (hub == null) return NotFound();
        db.LocationHubs.Remove(hub);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Verbindung prüfen: Gilt der Schlüssel beim Hub noch?</summary>
    [HttpPost("api/location-hubs/{id:guid}/connect")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Connect(Guid id, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (hub == null) return NotFound();
        await sync.EnsureAccessAsync(hub, ct, force: true);
        if (hub.Status == LocationHubStatus.Active) signal.Wake();
        return Ok(new { hub.Status, hub.LastError });
    }

    /// <summary>API-Schlüssel des Hubs hinterlegen (vergibt der Hub-Admin unter „Anwendungen“). Prüft ihn sofort und pusht alle
    /// eigenen Locations neu, weil ein anderer Schlüssel beim Hub eine andere Anwendung ist.</summary>
    [HttpPut("api/location-hubs/{id:guid}/api-key")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetKey(Guid id, HubKeyRequest req, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (hub == null) return NotFound();
        if (LocationHubSync.CheckKeyFormat(req.ApiKey) is { } error) return BadRequest(new { error });
        await sync.SetApiKeyAsync(hub, req.ApiKey, ct);
        return Ok(new { hub.Status, hub.LastError, keySource = sync.KeySource(hub), keyHint = sync.KeyHint(hub) });
    }

    /// <summary>Hinterlegten Schlüssel entfernen (beim Standard-Hub gilt danach wieder der Standardschlüssel, falls eingerichtet).</summary>
    [HttpDelete("api/location-hubs/{id:guid}/api-key")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> RemoveKey(Guid id, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (hub == null) return NotFound();
        await sync.SetApiKeyAsync(hub, null, ct);
        return Ok(new { hub.Status, hub.LastError, keySource = sync.KeySource(hub), keyHint = sync.KeyHint(hub) });
    }

    /// <summary>Alle eigenen Locations (außer abgeschalteten und gezogenen) an diesen Hub pushen.</summary>
    [HttpPost("api/location-hubs/{id:guid}/push-all")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> PushAll(Guid id, CancellationToken ct)
    {
        if (!await db.LocationHubs.AnyAsync(h => h.Id == id, ct)) return NotFound();
        var ids = await db.Locations.Where(l => !l.HubPushDisabled && l.PulledRecordId == null).Select(l => l.Id).ToListAsync(ct);
        foreach (var locationId in ids) await sync.MarkForPushAsync(locationId, id, ct);
        signal.Wake();
        return Ok(new { queued = ids.Count });
    }

    // ── Pushen ───────────────────────────────────────────────────────────────

    /// <summary>Eine oder mehrere Locations pushen ("Push to Larp-Locations"). Schaltet den Push für sie ein; gezogene Locations
    /// werden übersprungen (Änderungen dazu meldet die Orga beim Hub).</summary>
    [HttpPost("api/location-hubs/{id:guid}/push")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> PushMany(Guid id, PushManyRequest req, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == id && h.Enabled, ct);
        if (hub == null) return NotFound();
        var ids = (req.LocationIds ?? []).Distinct().Take(1000).ToList();
        var locations = await db.Locations.Where(l => ids.Contains(l.Id)).ToListAsync(ct);
        var queued = 0;
        foreach (var l in locations.Where(l => !l.IsPulled))
        {
            l.HubPushDisabled = false;
            await sync.MarkForPushAsync(l.Id, id, ct);
            queued++;
        }
        await db.SaveChangesAsync(ct);
        signal.Wake();
        return Ok(new { queued, skippedPulled = locations.Count(l => l.IsPulled), hubStatus = hub.Status });
    }

    // ── Je Location ──────────────────────────────────────────────────────────

    /// <summary>Stand der Location auf jedem angebundenen Hub; fragt aktive Hubs live nach (wurde dort etwas zusammengeführt oder entfernt?).</summary>
    [HttpGet("api/locations/{id:guid}/hubs")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> State(Guid id, CancellationToken ct)
    {
        var location = await db.Locations.AsNoTracking().Include(l => l.Documents).Include(l => l.Areas).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (location == null) return NotFound();
        await sync.EnsureDefaultHubAsync(ct);
        var hubs = await db.LocationHubs.Where(h => h.Enabled).OrderBy(h => h.CreatedAt).ToListAsync(ct);

        if (location.IsPulled)
        {
            var source = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == location.PulledFromHubId, ct);
            // Beim Öffnen gleich nachsehen, ob es beim Hub Neues gibt (sonst stündlich im Hintergrund)
            if (source is { Enabled: true, Status: LocationHubStatus.Active } && await pull.LoadAsync(id, ct) is { } tracked)
            {
                using var live = CancellationTokenSource.CreateLinkedTokenSource(ct);
                live.CancelAfter(TimeSpan.FromSeconds(8));
                var (item, _) = await pull.RecordAsync(source, location.PulledRecordId!.Value, live.Token);
                if (item != null)
                {
                    pull.CheckUpdate(tracked, item);
                    await db.SaveChangesAsync(ct);
                    location = tracked;
                }
            }
            return Ok(new
            {
                pulled = new
                {
                    hubId = location.PulledFromHubId, hubName = source?.Name, hubUrl = source?.BaseUrl, recordId = location.PulledRecordId,
                    uri = location.PulledRecordUri, pulledAt = location.PulledAt, eventProtected = await pull.EventProtectedAsync(id, ct),
                    updateAvailable = location.HubUpdateRevision != null, checkedAt = location.HubCheckedAt,
                },
                pushDisabled = true, skippedDocuments = 0, missingRights = 0,
                coordinates = LocationGeo.Of(location) is { } g ? new { lat = g.Lat, lng = g.Lng } : null,
                hubs = Array.Empty<object>(),
            });
        }

        var links = await db.LocationHubLinks.Where(l => l.LocationId == id).ToListAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(8));
        var unclear = new HashSet<Guid>();
        foreach (var hub in hubs.Where(h => h.Status == LocationHubStatus.Active))
        {
            var link = links.FirstOrDefault(l => l.HubId == hub.Id);
            if (link is { Withdraw: true }) continue;
            var known = link != null;
            // Ohne Stand: vielleicht früher schon gepusht (z.B. vor einer Neuinstallation), beim Hub nachsehen
            link ??= new LocationHubLink { Id = Guid.NewGuid(), LocationId = id, HubId = hub.Id };
            var found = await sync.RefreshLinkAsync(hub, link, cts.Token);
            if (found == null) unclear.Add(hub.Id);
            if (found == true && !known) { db.LocationHubLinks.Add(link); links.Add(link); await db.SaveChangesAsync(ct); }
        }

        // Als Kopie geladene Fassungen (gezogene Locations zu diesen Datensätzen)
        var variantIds = links.SelectMany(l => HubVariants.Read(l.VariantsJson)).Select(v => v.Id).Distinct().ToList();
        var copies = variantIds.Count == 0 ? [] : await db.Locations.AsNoTracking()
            .Where(l => l.PulledRecordId != null && variantIds.Contains(l.PulledRecordId.Value))
            .Select(l => new { l.Id, RecordId = l.PulledRecordId!.Value, l.PulledFromHubId }).ToListAsync(ct);
        Guid? CopyOf(Guid hubId, Guid recordId) => copies.FirstOrDefault(c => c.RecordId == recordId && c.PulledFromHubId == hubId)?.Id;

        var skipped = location.Documents.Count(d => !LocationHubSync.HubFileTypes.Contains(Path.GetExtension(d.FileName).ToLowerInvariant()));
        var missingRights = location.Documents.Count(d => LocationHubSync.HubFileTypes.Contains(Path.GetExtension(d.FileName).ToLowerInvariant())
                                                          && !LocationFileRights.Shareable(d.License, d.Author, d.AiGenerated))
                            + location.Areas.Count(a => a.BackgroundImageUrl != null && !LocationFileRights.Shareable(a.FloorPlanLicense, a.FloorPlanAuthor, a.FloorPlanAiGenerated));
        return Ok(new
        {
            pulled = (object?)null,
            pushDisabled = location.HubPushDisabled,
            skippedDocuments = skipped,
            missingRights,
            coordinates = LocationGeo.Of(location) is { } geo ? new { lat = geo.Lat, lng = geo.Lng } : null,
            hubs = hubs.Select(h => StateDto(h, links.FirstOrDefault(l => l.HubId == h.Id), location.HubPushDisabled, unclear.Contains(h.Id), CopyOf)),
        });
    }

    // ── Erweiterte Fassungen einer eigenen Location ──────────────────────────

    /// <summary>Neuerungen beim Hub für den Hinweis in der Liste: eigene Locations mit neuer oder geänderter erweiterter Fassung
    /// (kind "variants") und übernommene Locations mit neuerem Stand beim Hub (kind "update"). Stand der letzten Abfrage; der
    /// Hintergrundlauf fragt stündlich nach.</summary>
    [HttpGet("api/location-hubs/notices")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> Notices(CancellationToken ct)
    {
        var links = await db.LocationHubLinks.AsNoTracking()
            .Where(l => l.VariantsJson != null && !l.Withdraw && l.Hub.Enabled && db.Locations.Any(x => x.Id == l.LocationId && x.PulledRecordId == null))
            .ToListAsync(ct);
        var variants = links.Select(l => new { locationId = l.LocationId, hubId = l.HubId, count = HubVariants.Open(l).Count, kind = "variants" })
            .Where(x => x.count > 0);
        var updates = await db.Locations.AsNoTracking()
            .Where(l => l.PulledRecordId != null && l.HubUpdateRevision != null && db.LocationHubs.Any(h => h.Id == l.PulledFromHubId && h.Enabled))
            .Select(l => new { locationId = l.Id, hubId = l.PulledFromHubId!.Value, count = 1, kind = "update" }).ToListAsync(ct);
        return Ok(variants.Concat(updates));
    }

    /// <summary>Neuerung beim Hub zu einer übernommenen Location überspringen: Erst ein neuerer Stand gilt wieder als Neuerung.</summary>
    [HttpPost("api/locations/{id:guid}/hub-update/skip")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> SkipHubUpdate(Guid id, CancellationToken ct)
    {
        var location = await db.Locations.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (location == null) return NotFound();
        if (location.HubUpdateRevision is { } revision) location.HubSkippedRevision = revision;
        location.HubUpdateRevision = null;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private sealed record VariantContext(Location Location, LocationHub Hub, LocationHubLink Link, HubItem Item);

    /// <summary>Lädt eigene Location, Hub, Verknüpfung und die Fassung frisch vom Hub. Nur Fassungen, die der Hub zu dieser
    /// Location gemeldet hat.</summary>
    private async Task<(VariantContext? Context, IActionResult? Error)> VariantAsync(Guid id, Guid hubId, Guid recordId, CancellationToken ct)
    {
        var location = await pull.LoadAsync(id, ct);
        if (location == null) return (null, NotFound());
        if (location.IsPulled) return (null, BadRequest(new { error = L.T("locationhub.variant.pulledLocation") }));
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == hubId && h.Enabled, ct);
        var link = hub == null ? null : await db.LocationHubLinks.FirstOrDefaultAsync(l => l.LocationId == id && l.HubId == hubId, ct);
        if (hub == null || link == null) return (null, NotFound());
        if (HubVariants.Read(link.VariantsJson).All(v => v.Id != recordId))
            return (null, NotFound(new { error = L.T("locationhub.variant.notFound") }));
        var (item, error) = await pull.RecordAsync(hub, recordId, ct);
        if (item == null) return (null, BadRequest(new { error }));
        if (item.Status != "variant") return (null, BadRequest(new { error = L.T("locationhub.variant.notVariant") }));
        return (new VariantContext(location, hub, link, item), null);
    }

    /// <summary>Vergleich: worin unterscheidet sich die erweiterte Fassung von der eigenen Location?</summary>
    [HttpPost("api/locations/{id:guid}/hubs/{hubId:guid}/variants/{recordId:guid}/plan")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> VariantPlan(Guid id, Guid hubId, Guid recordId, CancellationToken ct)
    {
        var (c, error) = await VariantAsync(id, hubId, recordId, ct);
        if (c == null) return error!;
        var variant = HubVariants.Read(c.Link.VariantsJson).First(v => v.Id == recordId);
        return Ok(new
        {
            recordId, name = c.Item.Name, source = c.Item.Source ?? variant.Source, author = variant.Author, updatedAt = c.Item.UpdatedAt, version = c.Item.Version,
            eventProtected = await pull.EventProtectedAsync(id, ct),
            differences = pull.PlanOwn(c.Item, c.Location),
        });
    }

    /// <summary>
    /// Eigene Location mit der erweiterten Fassung überschreiben: je Feld ("hub" übernehmen, "local" behalten) oder mit all=true
    /// vollständig. Die Location bleibt eine eigene und wird danach wieder gepusht. Was nie an den Hub ging, bleibt stehen.
    /// </summary>
    [HttpPost("api/locations/{id:guid}/hubs/{hubId:guid}/variants/{recordId:guid}/apply")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> VariantApply(Guid id, Guid hubId, Guid recordId, VariantApplyRequest req, CancellationToken ct)
    {
        var (c, error) = await VariantAsync(id, hubId, recordId, ct);
        if (c == null) return error!;
        var fields = req.All
            ? LocationHubPull.Fields.ToList()
            : pull.PlanOwn(c.Item, c.Location).Select(p => p.Field).Where(f => req.Choices?.GetValueOrDefault(f) == "hub").ToList();
        var (taken, issues) = await pull.ApplyOwnAsync(c.Hub, c.Item, c.Location, fields, UserId(), ct);
        // Nur als erledigt merken, wenn nichts offen blieb (nicht geladene Dateien kommen beim nächsten Mal wieder)
        if (issues.All(i => i.Reason != PullIssue.Download)) HubVariants.MarkHandled(c.Link, recordId, c.Item.Version);
        await db.SaveChangesAsync(ct);
        if (taken.Count > 0) await sync.MarkChangedAsync(id, ct);
        return Ok(new { locationId = id, taken, issues });
    }

    /// <summary>Erweiterte Fassung als zusätzliche Location laden (gezogen vom Hub, wird nie zurückgepusht). Gibt es die Kopie
    /// schon, kommt sie zurück.</summary>
    [HttpPost("api/locations/{id:guid}/hubs/{hubId:guid}/variants/{recordId:guid}/copy")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> VariantCopy(Guid id, Guid hubId, Guid recordId, CancellationToken ct)
    {
        var (c, error) = await VariantAsync(id, hubId, recordId, ct);
        if (c == null) return error!;
        var existing = await db.Locations.Where(l => l.PulledFromHubId == hubId && l.PulledRecordId == recordId).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);
        HubVariants.MarkHandled(c.Link, recordId, c.Item.Version);
        if (existing is { } known)
        {
            await db.SaveChangesAsync(ct);
            return Ok(new { locationId = known, created = false, issues = Array.Empty<PullIssue>() });
        }
        var (location, issues) = await pull.ApplyAsync(c.Hub, c.Item, null, null, null, false, UserId(), ct);
        // Unterscheidbar vom Original in der Liste
        var by = c.Item.Source ?? "Larp-Locations";
        var suffix = " " + L.In(Languages.Default, "locationhub.variant.nameSuffix", ("by", by));
        if (!location.Name.EndsWith(suffix, StringComparison.Ordinal))
            location.Name = (location.Name.Length + suffix.Length > 200 ? location.Name[..(200 - suffix.Length)] : location.Name) + suffix;
        await db.SaveChangesAsync(ct);
        return Ok(new { locationId = location.Id, created = true, issues });
    }

    /// <summary>
    /// Eigene Version beim Hub einer anderen Version unterordnen (historisieren): Sie bleibt dort in der Versionsliste lesbar, gilt
    /// aber nicht mehr als aktuell. Ohne recordId (into = null) wird das zurückgenommen. Die Location hier ändert sich nicht.
    /// </summary>
    [HttpPost("api/locations/{id:guid}/hubs/{hubId:guid}/historize")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> HistorizeOwn(Guid id, Guid hubId, HistorizeOwnRequest req, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == hubId && h.Enabled, ct);
        var link = hub == null ? null : await db.LocationHubLinks.FirstOrDefaultAsync(l => l.LocationId == id && l.HubId == hubId && !l.Withdraw, ct);
        if (hub == null || link?.HubRecordId == null) return NotFound();
        if (req.Into is { } into && HubVariants.Read(link.VariantsJson).All(v => v.Id != into))
            return NotFound(new { error = L.T("locationhub.version.notFound") });
        if (await sync.HistorizeAsync(hub, link, req.Into, ct) is { } error) return BadRequest(new { error });
        return Ok(new { historizedInto = link.OwnHistorizedInto });
    }

    /// <summary>Hinweis auf diese Fassung ausblenden, bis sie beim Hub wieder geändert wird.</summary>
    [HttpPost("api/locations/{id:guid}/hubs/{hubId:guid}/variants/{recordId:guid}/dismiss")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> VariantDismiss(Guid id, Guid hubId, Guid recordId, CancellationToken ct)
    {
        var link = await db.LocationHubLinks.FirstOrDefaultAsync(l => l.LocationId == id && l.HubId == hubId, ct);
        var variant = link == null ? null : HubVariants.Read(link.VariantsJson).FirstOrDefault(v => v.Id == recordId);
        if (link == null || variant == null) return NotFound();
        HubVariants.MarkHandled(link, recordId, variant.Version);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Jetzt an diesen Hub pushen (auch Locations von vor der Anbindung oder solche, bei denen beim Anlegen "nein" gewählt
    /// wurde: der Push gilt danach für die Location).</summary>
    [HttpPost("api/locations/{id:guid}/hubs/{hubId:guid}/push")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> Push(Guid id, Guid hubId, CancellationToken ct)
    {
        var location = await db.Locations.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (location == null) return NotFound();
        if (location.IsPulled) return BadRequest(new { error = L.T("locationhub.push.pulledReportThere") });
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == hubId && h.Enabled, ct);
        if (hub == null) return NotFound();
        if (location.HubPushDisabled) { location.HubPushDisabled = false; await db.SaveChangesAsync(ct); }
        var link = await sync.MarkForPushAsync(id, hubId, ct);
        if (await sync.EnsureAccessAsync(hub, ct, force: true))
            await sync.PushLinkAsync(hub, link, ct);
        return Ok(StateDto(hub, link, false));
    }

    /// <summary>Push für diese Location ab- oder wieder einschalten. Abschalten zieht sie bei allen Hubs zurück.</summary>
    [HttpPut("api/locations/{id:guid}/hub-push")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> SetPush(Guid id, HubPushRequest req, CancellationToken ct)
    {
        var location = await db.Locations.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (location == null) return NotFound();
        if (location.IsPulled) return BadRequest(new { error = L.T("locationhub.push.pulledNotPushed") });
        if (location.HubPushDisabled == req.Disabled) return NoContent();
        location.HubPushDisabled = req.Disabled;
        await db.SaveChangesAsync(ct);
        if (req.Disabled) await sync.MarkWithdrawAsync(id, ct);
        else await sync.MarkChangedAsync(id, ct);
        return NoContent();
    }

    // ── Ziehen ───────────────────────────────────────────────────────────────

    /// <summary>Hubs für Abgleich und Ziehen (eingeschaltet, mit Stand des Schlüssels), Standard zuerst.</summary>
    [HttpGet("api/location-hubs/sources")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> Sources(CancellationToken ct)
    {
        await sync.EnsureDefaultHubAsync(ct);
        var hubs = await db.LocationHubs.AsNoTracking().Where(h => h.Enabled).OrderBy(h => h.CreatedAt).ToListAsync(ct);
        return Ok(hubs.Select(h => new { h.Id, h.Name, h.BaseUrl, h.Status, hasApiKey = sync.ApiKeyOf(h) != null }));
    }

    /// <summary>Locations des Hubs (Liste mit Suche). Markiert eigene (von hier gepushte) und schon übernommene.</summary>
    [HttpGet("api/location-hubs/catalog")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> Catalog([FromQuery] Guid? hubId, [FromQuery] string? q, [FromQuery] bool fresh, CancellationToken ct)
    {
        var hub = await HubAsync(hubId, ct);
        if (hub == null) return NotFound(new { error = L.T("locationhub.hub.noneConfigured") });
        var (items, error) = await pull.CatalogAsync(hub, fresh, ct);
        if (items == null) return Ok(new { hubId = hub.Id, hubName = hub.Name, error, items = Array.Empty<object>() });

        var site = await sync.SiteUrlAsync(ct);
        var pulled = await db.Locations.AsNoTracking().Where(l => l.PulledFromHubId == hub.Id && l.PulledRecordId != null)
            .Select(l => new { l.Id, l.PulledRecordId }).ToListAsync(ct);
        var localIds = (await db.Locations.AsNoTracking().Select(l => l.Id).ToListAsync(ct)).ToHashSet();
        var needle = LocationHubPull.NormalizeName(q);
        var list = items
            .Where(i => needle.Length == 0 || LocationHubPull.NormalizeName(i.Name + " " + i.Address).Contains(needle))
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(i =>
            {
                var own = LocationHubPull.OwnLocationId(i, site) is { } o && localIds.Contains(o) ? o : (Guid?)null;
                return ItemDto(i, own, pulled.FirstOrDefault(p => p.PulledRecordId == i.RecordId)?.Id);
            }).ToList();
        return Ok(new { hubId = hub.Id, hubName = hub.Name, error = (string?)null, total = items.Count, items = list });
    }

    /// <summary>Abgleich beim Anlegen: gibt es die Location beim Hub schon (gleiche Adresse, im Umkreis von 150 m, gleicher Name)?</summary>
    [HttpPost("api/location-hubs/match")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> Match(MatchRequest req, CancellationToken ct)
    {
        var hub = await HubAsync(req.HubId, ct);
        if (hub == null) return Ok(new { hubId = (Guid?)null, hubName = (string?)null, available = false, error = (string?)null, candidates = Array.Empty<object>() });
        var (items, error) = await pull.CatalogAsync(hub, fresh: false, ct);
        if (items == null) return Ok(new { hubId = (Guid?)hub.Id, hubName = (string?)hub.Name, available = false, error, candidates = Array.Empty<object>() });
        var site = await sync.SiteUrlAsync(ct);
        var pulled = await db.Locations.AsNoTracking().Where(l => l.PulledFromHubId == hub.Id && l.PulledRecordId != null)
            .Select(l => new { l.Id, l.PulledRecordId }).ToListAsync(ct);
        var localIds = (await db.Locations.AsNoTracking().Select(l => l.Id).ToListAsync(ct)).ToHashSet();
        var matches = LocationHubPull.Match(items, req.Name, req.Address, req.Latitude, req.Longitude);
        return Ok(new
        {
            hubId = (Guid?)hub.Id, hubName = (string?)hub.Name, available = true, error = (string?)null,
            candidates = matches.Select(m => new
            {
                reason = m.Reason, distanceMeters = m.DistanceMeters is { } d ? Math.Round(d) : (double?)null,
                item = ItemDto(m.Item, LocationHubPull.OwnLocationId(m.Item, site) is { } o && localIds.Contains(o) ? o : null,
                    pulled.FirstOrDefault(p => p.PulledRecordId == m.Item.RecordId)?.Id),
            }),
        });
    }

    /// <summary>Vorschau: was beim Ziehen passiert und welche Felder die Orga entscheiden muss.</summary>
    [HttpPost("api/location-hubs/{hubId:guid}/records/{recordId:guid}/plan")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> Plan(Guid hubId, Guid recordId, PullRequest req, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == hubId, ct);
        if (hub == null) return NotFound();
        var (item, error) = await pull.RecordAsync(hub, recordId, ct);
        if (item == null) return BadRequest(new { error });
        var (target, targetError) = await TargetAsync(hub, item, req.LocationId, ct);
        if (targetError != null) return BadRequest(new { error = targetError });
        var protectedByEvent = target != null && await pull.EventProtectedAsync(target.Id, ct);
        var plan = pull.Plan(item, target, target == null ? Input(req) : null, protectedByEvent);
        return Ok(new
        {
            recordId = item.RecordId, name = item.Name, uri = item.Uri, locationId = target?.Id, eventProtected = protectedByEvent,
            conflicts = plan.Where(p => p.Action == "conflict"), updates = plan.Where(p => p.Action == "take"),
        });
    }

    /// <summary>Ziehen: neue Location anlegen oder die gezogene aktualisieren. Konflikte brauchen eine Entscheidung je Feld.</summary>
    [HttpPost("api/location-hubs/{hubId:guid}/records/{recordId:guid}/apply")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> Apply(Guid hubId, Guid recordId, PullRequest req, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == hubId, ct);
        if (hub == null) return NotFound();
        var (item, error) = await pull.RecordAsync(hub, recordId, ct);
        if (item == null) return BadRequest(new { error });
        var (target, targetError) = await TargetAsync(hub, item, req.LocationId, ct);
        if (targetError != null) return BadRequest(new { error = targetError });
        var protectedByEvent = target != null && await pull.EventProtectedAsync(target.Id, ct);
        var input = target == null ? Input(req) : null;
        var plan = pull.Plan(item, target, input, protectedByEvent);
        var open = plan.Where(p => p.Action == "conflict" && req.Choices?.GetValueOrDefault(p.Field) is not ("hub" or "local")).ToList();
        if (open.Count > 0) return Conflict(new { error = L.T("locationhub.pull.decideEachField"), conflicts = open });
        var (location, issues) = await pull.ApplyAsync(hub, item, target, input, req.Choices, protectedByEvent, UserId(), ct);
        return Ok(new { locationId = location.Id, created = target == null, issues });
    }

    /// <summary>Alle Locations des Hubs ziehen: neue anlegen, gezogene aktualisieren (ohne Rückfrage nur, wo hier nichts geändert ist
    /// und keine Veranstaltung läuft oder kommt). Eigene gepushte überspringt es; mögliche Doppelte zu eigenen Locations und Konflikte
    /// kommen als Liste zurück, die die Orga einzeln abarbeitet, dazu Locations mit nicht übernommenen Dateien (incomplete).</summary>
    [HttpPost("api/location-hubs/{hubId:guid}/pull-all")]
    [Authorize(Policy = "EditLocations")]
    public async Task<IActionResult> PullAll(Guid hubId, CancellationToken ct)
    {
        var hub = await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == hubId, ct);
        if (hub == null) return NotFound();
        var (items, error) = await pull.CatalogAsync(hub, fresh: true, ct);
        if (items == null) return BadRequest(new { error });

        var site = await sync.SiteUrlAsync(ct);
        var unlinked = await db.Locations.AsNoTracking().Where(l => l.PulledRecordId == null)
            .Select(l => new { l.Id, l.Name, l.Address, l.Latitude, l.Longitude }).ToListAsync(ct);
        var userId = UserId();
        int created = 0, updated = 0, unchanged = 0, own = 0;
        var conflicts = new List<object>();
        var review = new List<object>();
        var incomplete = new List<object>();
        void AddIncomplete(HubItem item, Location l, List<PullIssue> issues)
        {
            if (issues.Count > 0) incomplete.Add(new { recordId = item.RecordId, locationId = l.Id, name = l.Name, issues });
        }
        foreach (var item in items)
        {
            if (LocationHubPull.OwnLocationId(item, site) is { } ownId && unlinked.Any(u => u.Id == ownId)) { own++; continue; }
            var linkedId = await db.Locations.Where(l => l.PulledFromHubId == hub.Id && l.PulledRecordId == item.RecordId).Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);
            if (linkedId is { } lid)
            {
                var target = (await pull.LoadAsync(lid, ct))!;
                var protectedByEvent = await pull.EventProtectedAsync(lid, ct);
                var plan = pull.Plan(item, target, null, protectedByEvent);
                if (plan.Count == 0) { unchanged++; continue; }
                if (plan.Any(p => p.Action == "conflict"))
                {
                    conflicts.Add(new { recordId = item.RecordId, locationId = lid, name = target.Name, eventProtected = protectedByEvent, count = plan.Count(p => p.Action == "conflict") });
                    continue;
                }
                var (_, issues) = await pull.ApplyAsync(hub, item, target, null, null, protectedByEvent, userId, ct);
                AddIncomplete(item, target, issues);
                if (issues.Count(i => i.Reason == PullIssue.Download) < plan.Count) updated++;
                continue;
            }
            // Gibt es hier schon eine eigene Location dazu? Dann nicht doppelt anlegen, sondern die Orga fragen
            var similar = unlinked.FirstOrDefault(u => LocationHubPull.Match([item], u.Name, u.Address, u.Latitude, u.Longitude, 1).Count > 0);
            if (similar != null)
            {
                review.Add(new { recordId = item.RecordId, name = item.Name, address = item.Address, localLocationId = similar.Id, localName = similar.Name });
                continue;
            }
            var (location, newIssues) = await pull.ApplyAsync(hub, item, null, null, null, false, userId, ct);
            AddIncomplete(item, location, newIssues);
            created++;
        }
        return Ok(new { created, updated, unchanged, own, conflicts, review, incomplete });
    }

    // ── Hilfen ───────────────────────────────────────────────────────────────

    private async Task<LocationHub?> HubAsync(Guid? hubId, CancellationToken ct)
    {
        await sync.EnsureDefaultHubAsync(ct);
        return hubId is { } id
            ? await db.LocationHubs.FirstOrDefaultAsync(h => h.Id == id && h.Enabled, ct)
            : await sync.DefaultHubAsync(ct);
    }

    /// <summary>Ziel beim Ziehen: die angegebene oder die schon zu diesem Datensatz gezogene Location, sonst neu (null).</summary>
    private async Task<(Location? Target, string? Error)> TargetAsync(LocationHub hub, HubItem item, Guid? locationId, CancellationToken ct)
    {
        var id = locationId ?? await db.Locations.Where(l => l.PulledFromHubId == hub.Id && l.PulledRecordId == item.RecordId)
            .Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);
        if (id == null) return (null, null);
        var target = await pull.LoadAsync(id.Value, ct);
        if (target == null) return (null, L.T("locations.notFound"));
        if (!target.IsPulled) return (null, L.T("locationhub.pull.ownLocation"));
        return (target, null);
    }

    private static PullInput? Input(PullRequest req) =>
        req.Name == null && req.Address == null && req.Description == null && req.Latitude == null
            ? null
            : new PullInput(req.Name, req.Address, req.Description, req.Latitude, req.Longitude);

    private static object ItemDto(HubItem i, Guid? ownLocationId, Guid? pulledLocationId)
    {
        var areas = (i.Data["areas"] as JsonArray)?.Count ?? 0;
        var rooms = (i.Data["areas"] as JsonArray)?.OfType<JsonObject>()
            .Sum(a => (a["rooms"] as JsonArray)?.Count ?? 0) ?? 0;
        var documents = ((i.Data["documents"] as JsonArray)?.Count ?? 0) + ((i.Data["images"] as JsonArray)?.Count ?? 0);
        return new
        {
            recordId = i.RecordId, uri = i.Uri, name = i.Name, address = i.Address,
            lat = i.Geo?.Lat, lng = i.Geo?.Lng,
            types = (int)LocationHubPull.TypesFromKeys(((i.Data["locationTypes"] as JsonArray) ?? [])
                .OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : "").Where(s => s.Length > 0)),
            maxCapacity = i.Data["maxCapacity"] is JsonValue mc && mc.TryGetValue<int>(out var cap) ? cap : (int?)null,
            areas, rooms, documents, updatedAt = i.UpdatedAt, source = i.Source,
            ownLocationId, pulledLocationId,
        };
    }

    /// <param name="unclear">Der Hub war gerade nicht erreichbar oder hat unklar geantwortet: gezeigt wird der letzte bekannte Stand.</param>
    private static object StateDto(LocationHub hub, LocationHubLink? link, bool pushDisabled, bool unclear = false, Func<Guid, Guid, Guid?>? copyOf = null)
    {
        var open = link == null || link.Withdraw ? [] : HubVariants.Open(link).Select(v => v.Id).ToHashSet();
        var state = pushDisabled ? (link is { Withdraw: true } ? "withdrawing" : "disabled")
            : link == null ? "notInHub"
            : link.Withdraw ? "withdrawing"
            : link.Dirty ? "queued"
            : link.HubStatus == "merged" ? "merged"
            : link.HubStatus is "hidden" or "deleted" ? "removed"
            : link.HubRecordId != null ? "inHub"
            : link.LastError != null ? "error"
            : "notInHub";
        return new
        {
            hubId = hub.Id, hubName = hub.Name, hubUrl = hub.BaseUrl, hubStatus = hub.Status, hubError = hub.LastError, hub.AutoPush,
            state, hubVersion = link?.HubVersion, hubUri = link?.HubUri, pushedAt = link?.PushedAt, changedAt = link?.ChangedAt,
            lastError = link?.LastError, nextAttemptAt = link?.NextAttemptAt, unclear,
            // Stand der eigenen Version in der Versionsliste des Hubs (nur nach frischer Abfrage bekannt)
            ownHistorizedInto = link?.OwnHistorizedInto, ownIsCurrent = link?.OwnIsCurrent,
            // Erweiterte Fassungen beim Hub: isNew = neu oder seit dem letzten Mal geändert
            variants = link == null || link.Withdraw ? [] : HubVariants.Read(link.VariantsJson).Select(v => new
            {
                recordId = v.Id, v.Version, v.UpdatedAt, v.Source, v.Author, isNew = open.Contains(v.Id), copyLocationId = copyOf?.Invoke(hub.Id, v.Id),
                // current: beim Hub die aktuelle Version; historizedInto: vom Urheber untergeordnet (nur noch zum Nachlesen)
                current = v.Current, historizedInto = v.HistorizedInto,
            }),
        };
    }

    private Guid UserId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public record HubRequest(string? Name, string? BaseUrl, bool? Enabled, bool? AutoPush, string? ApiKey = null);
public record HubKeyRequest(string? ApiKey);
public record HubPushRequest(bool Disabled);
/// <summary>Eigene Location mit einer erweiterten Fassung überschreiben: je Feld "hub" oder "local", oder alles (All).</summary>
public record VariantApplyRequest(Dictionary<string, string>? Choices, bool All = false);
/// <summary>Eigene Version beim Hub unterordnen; Into = null nimmt das zurück.</summary>
public record HistorizeOwnRequest(Guid? Into);
public record PushManyRequest(List<Guid>? LocationIds);
public record MatchRequest(Guid? HubId, string? Name, string? Address, double? Latitude, double? Longitude);
public record PullRequest(Guid? LocationId, string? Name, string? Address, string? Description, double? Latitude, double? Longitude,
    Dictionary<string, string>? Choices);
