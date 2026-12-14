using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Pusht Locations an Exchange Hubs (z.B. larp-locations.eu): Stammdaten, Links, Dokumente (PDF/Bilder), Areale mit Räumen und
/// Grundrissen. Nie Teilnehmerdaten: Zimmerverteilungen gehören zur Veranstaltung und werden nicht gelesen. Von einem Hub
/// gezogene Locations werden nie gepusht; Ziehen: <see cref="LocationHubPull"/>.
///
/// Ablauf: Jede Änderung an einer Location markiert ihre Verknüpfung zu jedem Hub mit automatischer Lieferung als "dirty"
/// (<see cref="MarkChangedAsync"/>). Der <see cref="LocationHubWorker"/> liefert im Hintergrund. Ältere Locations liefert man von Hand.
///
/// Zugang nur per API-Schlüssel: Der Hub-Admin legt beim Hub eine Anwendung an, ein Admin dieser Instanz hinterlegt den
/// Schlüssel (<see cref="SetApiKeyAsync"/>). Für die Entwicklung gilt beim Standard-Hub ersatzweise <c>LocationHubs:DefaultApiKey</c>
/// aus der Konfiguration (Umgebung des Testsystems, nie im Code oder in der Release-Konfiguration), solange kein eigener
/// Schlüssel hinterlegt ist.
/// </summary>
public class LocationHubSync(
    AppDbContext db,
    IHttpClientFactory httpFactory,
    IDataProtectionProvider dataProtection,
    IConfiguration config,
    LocationHubSignal signal,
    ILogger<LocationHubSync> logger)
{
    public const string HttpClientName = "location-hub";
    public const string Dataset = "locations";
    public const int BatchPerRun = 25;
    /// <summary>Endungen, die der Hub annimmt (JPEG, PNG, WebP, PDF); andere Dokumente bleiben in der Instanz.</summary>
    public static readonly string[] HubFileTypes = [".pdf", ".jpg", ".jpeg", ".png", ".webp"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IDataProtector Protector => dataProtection.CreateProtector(LocationHub.ApiKeyProtectorPurpose);

    /// <summary>Nur für Tests und Entwicklung: Hubs im lokalen Netz und ohne https zulassen.</summary>
    public bool AllowPrivate => config.GetValue("LocationHubs:AllowPrivateNetworks", false);

    /// <summary>Hub für Abgleich und Ziehen, wenn keiner gewählt ist: der älteste eingeschaltete (Standard larp-locations.eu).</summary>
    public Task<LocationHub?> DefaultHubAsync(CancellationToken ct) =>
        db.LocationHubs.Where(h => h.Enabled).OrderBy(h => h.CreatedAt).FirstOrDefaultAsync(ct);

    /// <summary>Hub-Adresse wie eingegeben: Basisadresse ohne Pfad, optional mit dem Schlüssel als Parameter
    /// (https://larp-locations.eu/?key=ehk_…, auch apiKey/api_key). Liefert Adresse, Schlüssel (oder null) und Fehlertext.</summary>
    public static (string? Url, string? Key, string? Error) ParseAddress(string? raw, bool allowHttp)
    {
        var text = (raw ?? "").Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.UserInfo.Length > 0 || u.AbsolutePath is not ("/" or "") || !string.IsNullOrEmpty(u.Fragment))
            return (null, null, L.T("locationhub.address.format"));
        if (u.Scheme != Uri.UriSchemeHttps && !(allowHttp && u.Scheme == Uri.UriSchemeHttp))
            return (null, null, L.T("locationhub.address.httpsRequired"));
        string? key = null;
        foreach (var part in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var name = Uri.UnescapeDataString(eq < 0 ? part : part[..eq]);
            if (name is not ("key" or "apiKey" or "api_key" or "apikey"))
                return (null, null, L.T("locationhub.address.unknownParameter", ("name", name)));
            key = eq < 0 ? null : Uri.UnescapeDataString(part[(eq + 1)..]).Trim();
        }
        return (u.GetLeftPart(UriPartial.Authority), string.IsNullOrEmpty(key) ? null : key, null);
    }

    // ── Markieren ────────────────────────────────────────────────────────────

    /// <summary>Location geändert: Zeitpunkt der letzten Änderung setzen und an alle aktiven Hubs mit automatischer Lieferung
    /// erneut liefern (speichert selbst). Wird nach jeder Änderung an der Location oder ihren Teilen aufgerufen.</summary>
    public async Task MarkChangedAsync(Guid locationId, CancellationToken ct = default)
    {
        var location = await db.Locations.FirstOrDefaultAsync(l => l.Id == locationId, ct);
        if (location == null) return;
        location.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (location.HubPushDisabled || location.IsPulled) return;
        var hubs = await db.LocationHubs.Where(h => h.Enabled && h.AutoPush && h.Status != LocationHubStatus.Rejected).Select(h => h.Id).ToListAsync(ct);
        if (hubs.Count == 0) return;
        foreach (var hubId in hubs) await TouchAsync(locationId, hubId, ct);
        await db.SaveChangesAsync(ct);
        signal.Wake();
    }

    /// <summary>Von Hand an einen Hub liefern (auch ohne automatische Lieferung, auch für ältere Locations).</summary>
    public async Task<LocationHubLink> MarkForPushAsync(Guid locationId, Guid hubId, CancellationToken ct = default)
    {
        var link = await TouchAsync(locationId, hubId, ct);
        link.NextAttemptAt = null;
        link.Attempts = 0;
        link.PayloadHash = null;   // erzwingt eine Lieferung, auch wenn sich nichts geändert hat
        await db.SaveChangesAsync(ct);
        return link;
    }

    /// <summary>Location gelöscht oder Lieferung abgeschaltet: bei allen Hubs zurückziehen (speichert selbst).</summary>
    /// <param name="release">Location hier gelöscht: Der Eintrag bleibt beim Hub und geht in dessen Besitz über, statt dort zu
    /// verschwinden.</param>
    public async Task MarkWithdrawAsync(Guid locationId, CancellationToken ct = default, bool release = false)
    {
        var links = await db.LocationHubLinks.Where(l => l.LocationId == locationId).ToListAsync(ct);
        foreach (var l in links)
        {
            if (l.HubRecordId == null && l.PushedAt == null) { db.LocationHubLinks.Remove(l); continue; }
            l.Withdraw = true;
            l.Release = release;
            l.Dirty = false;
            l.NextAttemptAt = null;
            l.Attempts = 0;
        }
        await db.SaveChangesAsync(ct);
        signal.Wake();
    }

    private async Task<LocationHubLink> TouchAsync(Guid locationId, Guid hubId, CancellationToken ct)
    {
        var link = db.LocationHubLinks.Local.FirstOrDefault(l => l.LocationId == locationId && l.HubId == hubId)
                   ?? await db.LocationHubLinks.FirstOrDefaultAsync(l => l.LocationId == locationId && l.HubId == hubId, ct);
        if (link == null)
        {
            link = new LocationHubLink { Id = Guid.NewGuid(), LocationId = locationId, HubId = hubId };
            db.LocationHubLinks.Add(link);
        }
        link.Dirty = true;
        link.Withdraw = false;
        link.Release = false;
        link.ChangedAt = DateTime.UtcNow;
        return link;
    }

    // ── Standard-Hub ─────────────────────────────────────────────────────────

    /// <summary>Legt einmalig den Standard-Hub an (LocationHubs:DefaultUrl, leer = keiner). Ein gelöschter kommt nicht wieder.</summary>
    public async Task EnsureDefaultHubAsync(CancellationToken ct)
    {
        var url = config["LocationHubs:DefaultUrl"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(url)) return;
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null) { settings = new SiteSettings { Id = Guid.NewGuid() }; db.SiteSettings.Add(settings); }
        if (settings.DefaultLocationHubSeeded) return;
        if (!await db.LocationHubs.AnyAsync(h => h.BaseUrl == url, ct))
            db.LocationHubs.Add(new LocationHub { Id = Guid.NewGuid(), Name = config["LocationHubs:DefaultName"] ?? new Uri(url).Host, BaseUrl = url });
        settings.DefaultLocationHubSeeded = true;
        await db.SaveChangesAsync(ct);
    }

    // ── Hintergrundlauf ──────────────────────────────────────────────────────

    /// <summary>Ein Durchlauf: je Hub anmelden bzw. Freigabe prüfen, dann Rückzüge und Lieferungen abarbeiten.</summary>
    public async Task<int> ProcessAsync(CancellationToken ct)
    {
        var done = 0;
        var hubs = await db.LocationHubs.Where(h => h.Enabled).ToListAsync(ct);
        foreach (var hub in hubs)
        {
            var now = DateTime.UtcNow;
            var due = db.LocationHubLinks.Where(l => l.HubId == hub.Id && (l.Dirty || l.Withdraw) && (l.NextAttemptAt == null || l.NextAttemptAt <= now));
            if (!await due.AnyAsync(ct)) continue;
            if (!await EnsureAccessAsync(hub, ct)) continue;

            foreach (var link in await due.OrderBy(l => l.ChangedAt).Take(BatchPerRun).ToListAsync(ct))
            {
                if (link.Withdraw) await WithdrawLinkAsync(hub, link, ct);
                else await PushLinkAsync(hub, link, ct);
                done++;
                if (hub.Status != LocationHubStatus.Active) break;   // Schlüssel ungültig geworden
            }
        }
        return done;
    }

    /// <summary>Wie oft der Hintergrundlauf bei den Hubs nachfragt, ob es zu einer gepushten Location erweiterte Fassungen gibt.</summary>
    public static readonly TimeSpan VariantCheckEvery = TimeSpan.FromHours(1);

    /// <summary>Fragt für einige gepushte Locations den Stand beim Hub ab (älteste Abfrage zuerst), damit die Liste der Locations
    /// von selbst auf erweiterte Fassungen hinweist. Nur aktive Hubs, je Lauf wenige.</summary>
    public async Task<int> RefreshVariantsAsync(CancellationToken ct, int max = 10)
    {
        var done = 0;
        var before = DateTime.UtcNow - VariantCheckEvery;
        foreach (var hub in await db.LocationHubs.Where(h => h.Enabled && h.Status == LocationHubStatus.Active).ToListAsync(ct))
        {
            var due = await db.LocationHubLinks
                .Where(l => l.HubId == hub.Id && l.HubRecordId != null && !l.Withdraw && (l.VariantsCheckedAt == null || l.VariantsCheckedAt < before))
                .OrderBy(l => l.VariantsCheckedAt).Take(max - done).ToListAsync(ct);
            foreach (var link in due)
            {
                // Nicht erreichbar: später wieder, aber nicht in jedem Lauf dieselben
                if (await RefreshLinkAsync(hub, link, ct) == null) { link.VariantsCheckedAt = DateTime.UtcNow; await db.SaveChangesAsync(ct); }
                done++;
            }
            if (done >= max) break;
        }
        return done;
    }

    // ── API-Schlüssel ────────────────────────────────────────────────────────

    public static string NoKeyError => L.T("locationhub.key.missing");
    public static string KeyRejectedError => L.T("locationhub.key.rejected");

    /// <summary>
    /// Standardschlüssel für die Entwicklung (<c>LocationHubs:DefaultApiKey</c>): gilt nur für den Standard-Hub
    /// (<c>LocationHubs:DefaultUrl</c>) und nur, solange dort kein eigener Schlüssel hinterlegt ist.
    /// </summary>
    public string? DefaultKeyFor(LocationHub hub)
    {
        var key = config["LocationHubs:DefaultApiKey"]?.Trim();
        var url = config["LocationHubs:DefaultUrl"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(url)) return null;
        return string.Equals(url, hub.BaseUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) ? key : null;
    }

    /// <summary>Schlüssel, mit dem die Instanz beim Hub auftritt: der hinterlegte, sonst der Standardschlüssel, sonst keiner.</summary>
    public string? ApiKeyOf(LocationHub hub) => hub.ApiKeyProtected != null ? Protector.Unprotect(hub.ApiKeyProtected) : DefaultKeyFor(hub);

    /// <summary>"assigned" (vom Admin hinterlegt), "default" (Standardschlüssel der Entwicklung) oder null.</summary>
    public string? KeySource(LocationHub hub) => hub.ApiKeyProtected != null ? "assigned" : DefaultKeyFor(hub) != null ? "default" : null;

    /// <summary>Anfang des Schlüssels zum Wiedererkennen (wie die Anzeige beim Hub, z. B. "ehk_3fA9…").</summary>
    public string? KeyHint(LocationHub hub) => ApiKeyOf(hub) is { } k ? k[..Math.Min(8, k.Length)] + "…" : null;

    /// <summary>Format eines Exchange-Hub-Schlüssels prüfen; Fehlertext oder null.</summary>
    public static string? CheckKeyFormat(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return L.T("locationhub.key.required");
        key = key.Trim();
        if (!key.StartsWith("ehk_", StringComparison.Ordinal) || key.Length is < 20 or > 200 || key.Any(char.IsWhiteSpace))
            return L.T("locationhub.key.invalidFormat");
        return null;
    }

    /// <summary>
    /// Admin hinterlegt einen Schlüssel (null = entfernen). Ein anderer Schlüssel ist beim Hub eine andere Anwendung: der bisherige
    /// Lieferstand wird vergessen und alle Locations (außer abgeschalteten) werden neu geliefert. Prüft den Zugang sofort.
    /// </summary>
    public async Task SetApiKeyAsync(LocationHub hub, string? key, CancellationToken ct)
    {
        hub.ApiKeyProtected = key == null ? null : Protector.Protect(key.Trim());
        hub.Status = LocationHubStatus.New;
        hub.LastError = null;
        hub.LastCheckAt = null;
        db.LocationHubLinks.RemoveRange(await db.LocationHubLinks.Where(l => l.HubId == hub.Id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        if (ApiKeyOf(hub) == null) return;
        await CheckAccessAsync(hub, ct);
        if (hub.Enabled && hub.AutoPush)
        {
            foreach (var id in await db.Locations.Where(l => !l.HubPushDisabled && l.PulledRecordId == null).Select(l => l.Id).ToListAsync(ct))
                await MarkForPushAsync(id, hub.Id, ct);
            signal.Wake();
        }
    }

    /// <summary>
    /// Hat die Instanz Zugang? Ohne Schlüssel nie. Sonst fragt sie den Hub (whoami); ein abgelehnter oder wartender Zugang wird
    /// höchstens alle 10 Minuten neu geprüft (z. B. nachdem der Hub-Admin die Anwendung wieder eingeschaltet hat).
    /// </summary>
    public async Task<bool> EnsureAccessAsync(LocationHub hub, CancellationToken ct, bool force = false)
    {
        if (ApiKeyOf(hub) == null)
        {
            if (hub.Status != LocationHubStatus.New || hub.LastError != NoKeyError)
            {
                hub.Status = LocationHubStatus.New;
                hub.LastError = NoKeyError;
                await db.SaveChangesAsync(ct);
            }
            return false;
        }
        if (hub.Status == LocationHubStatus.Active && !force) return true;
        if (!force && hub.LastCheckAt != null && DateTime.UtcNow - hub.LastCheckAt < TimeSpan.FromMinutes(10)) return false;
        return await CheckAccessAsync(hub, ct);
    }

    /// <summary>Gilt der Schlüssel (whoami)? 403 mit pending = wartet auf Freigabe, 401 = abgelehnt/gesperrt.</summary>
    public async Task<bool> CheckAccessAsync(LocationHub hub, CancellationToken ct)
    {
        hub.LastCheckAt = DateTime.UtcNow;
        try
        {
            using var response = await Send(hub, HttpMethod.Get, "v1/whoami", null, ct);
            var json = await ReadJsonAsync(response, ct);
            hub.LastContactAt = DateTime.UtcNow;
            if (response.IsSuccessStatusCode)
            {
                hub.Status = LocationHubStatus.Active;
                hub.LastError = null;
            }
            else if (response.StatusCode == HttpStatusCode.Forbidden && json?["pending"]?.GetValue<bool>() == true)
            {
                hub.Status = LocationHubStatus.Pending;
                hub.LastError = null;
            }
            else if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                hub.Status = LocationHubStatus.Rejected;
                hub.LastError = KeyRejectedError;
            }
            else hub.LastError = HubResponds(response, json);
            await db.SaveChangesAsync(ct);
            return hub.Status == LocationHubStatus.Active;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return await Fail(hub, L.T("locationhub.error.hubUnreachable", ("error", e.Message)), ct);
        }
    }

    // ── Liefern ──────────────────────────────────────────────────────────────

    public async Task PushLinkAsync(LocationHub hub, LocationHubLink link, CancellationToken ct)
    {
        var location = await LoadLocationAsync(link.LocationId, ct);
        if (location == null || location.HubPushDisabled || location.IsPulled)
        {
            link.Dirty = false;
            link.Withdraw = link.HubRecordId != null;
            await db.SaveChangesAsync(ct);
            return;
        }

        var draft = BuildDraft(location, await SiteUrlAsync(ct));
        var hash = Hash(draft);
        try
        {
            if (hash == link.PayloadHash && link.HubRecordId != null)
            {
                link.Dirty = false;
                link.LastError = null;
                await db.SaveChangesAsync(ct);
                return;
            }

            var data = await ResolveFilesAsync(hub, draft, ct);
            var body = new { records = new[] { new { externalId = location.Id.ToString(), data } } };
            using var response = await Send(hub, HttpMethod.Post, $"v1/datasets/{Dataset}/records", JsonContent.Create(body, options: Json), ct);
            var json = await ReadJsonAsync(response, ct);
            if (await HandleAuthErrorAsync(hub, response, json, ct)) { await Retry(link, L.T("locationhub.error.accessMissing"), ct); return; }
            if (!response.IsSuccessStatusCode) { await Retry(link, HubResponds(response, json), ct); return; }

            var result = json?["results"]?[0];
            var outcome = result?["outcome"]?.GetValue<string>();
            if (outcome == "invalid")
            {
                // Inhaltlicher Fehler: nicht endlos wiederholen, erst nach der nächsten Änderung
                link.Dirty = false;
                link.LastError = L.T("locationhub.error.rejectedByHub", ("error", result?["error"]?.GetValue<string>() ?? L.T("locationhub.error.invalid")));
                link.Attempts = 0;
                await db.SaveChangesAsync(ct);
                return;
            }
            link.PayloadHash = hash;
            link.PushedAt = DateTime.UtcNow;
            link.Dirty = false;
            link.Attempts = 0;
            link.NextAttemptAt = null;
            link.LastError = null;
            if (result?["id"]?.GetValue<string>() is { } id && Guid.TryParse(id, out var recordId)) link.HubRecordId = recordId;
            hub.LastContactAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            await RefreshLinkAsync(hub, link, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            await Retry(link, L.T("locationhub.error.hubUnreachable", ("error", e.Message)), ct);
        }
    }

    public async Task WithdrawLinkAsync(LocationHub hub, LocationHubLink link, CancellationToken ct)
    {
        try
        {
            // Hier gelöscht: an den Hub übergeben (der Eintrag bleibt dort), sonst zurückziehen
            using var response = link.Release
                ? await Send(hub, HttpMethod.Post, $"v1/datasets/{Dataset}/records/{link.LocationId}/release", null, ct)
                : await Send(hub, HttpMethod.Delete, $"v1/datasets/{Dataset}/records/{link.LocationId}", null, ct);
            var json = await ReadJsonAsync(response, ct);
            if (await HandleAuthErrorAsync(hub, response, json, ct)) { await Retry(link, L.T("locationhub.error.accessMissing"), ct); return; }
            if (link.Release && response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed && json?["outcome"] == null)
            {
                // Hub vor 0.6.0 kennt die Übergabe nicht: der Eintrag bleibt dort unverändert stehen, bis der Hub aktualisiert ist
                await Retry(link, L.T("locationhub.release.notSupported"), ct);
                return;
            }
            // Auch 404 ist ein Fehler: Für einen unbekannten Datensatz antwortet der Hub 200 ("unchanged"). 404 heißt dort "Hub aus"
            // oder "Datentyp fehlt", sonst antwortet gar kein Hub. Die Location kann dann noch dort liegen.
            if (!response.IsSuccessStatusCode)
            {
                await Retry(link, L.T(link.Release ? "locationhub.release.failed" : "locationhub.withdraw.failed", ("status", (int)response.StatusCode), ("error", ErrorText(json))), ct);
                return;
            }
            var stillThere = await db.Locations.AnyAsync(l => l.Id == link.LocationId, ct);
            if (!stillThere) db.LocationHubLinks.Remove(link);
            else
            {
                link.Withdraw = false;
                link.Release = false;
                link.VariantsJson = null;
                link.HubStatus = "deleted";
                link.PayloadHash = null;
                link.LastError = null;
                link.Attempts = 0;
                link.NextAttemptAt = null;
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            await Retry(link, L.T("locationhub.error.hubUnreachable", ("error", e.Message)), ct);
        }
    }

    /// <summary>So antwortet der Hub (404), wenn er die Location nicht hat, seit es die Abfrage gibt (0.3.0). Jedes andere 404 ist unklar:
    /// Hub-Funktion aus, Datentyp fehlt, Hub vor 0.3.0, Addon oder ganze Seite weg.</summary>
    public const string NotInHubError = "Nicht im Hub";

    /// <summary>Fragt beim Hub nach, ob und in welcher Version die Location dort liegt (beim Öffnen einer Location).
    /// false = sicher nicht (mehr) dort, null = nicht erreichbar oder unklar: dann bleibt der letzte bekannte Stand.</summary>
    public async Task<bool?> RefreshLinkAsync(LocationHub hub, LocationHubLink link, CancellationToken ct)
    {
        try
        {
            using var response = await Send(hub, HttpMethod.Get, $"v1/datasets/{Dataset}/records/own/{link.LocationId}", null, ct);
            var json = await ReadJsonAsync(response, ct);
            if (response.StatusCode == HttpStatusCode.NotFound && ErrorText(json) == NotInHubError)
            {
                link.HubRecordId = null;
                link.HubVersion = null;
                link.HubUri = null;
                link.HubStatus = null;
                link.PayloadHash = null;
                link.VariantsJson = null;
                link.VariantsCheckedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return false;
            }
            if (await HandleAuthErrorAsync(hub, response, json, ct) || !response.IsSuccessStatusCode || json == null) return null;
            if (json["id"]?.GetValue<string>() is { } id && Guid.TryParse(id, out var rid)) link.HubRecordId = rid;
            link.HubVersion = json["version"]?.GetValue<int>();
            link.HubUri = json["uri"]?.GetValue<string>();
            link.HubStatus = json["status"]?.GetValue<string>();
            // Erweiterte Fassungen (ab Exchange Hub 0.6.0; ältere Hubs melden keine)
            link.VariantsJson = HubVariants.Write(HubVariants.Parse(json["variants"]));
            link.VariantsCheckedAt = DateTime.UtcNow;
            // Stand der eigenen Version in der Versionsliste (ab Exchange Hub 0.7.0), nur für diese Abfrage
            link.OwnHistorizedInto = Guid.TryParse(json["historizedInto"]?.GetValue<string>(), out var ownInto) ? ownInto : null;
            link.OwnIsCurrent = json["isCurrent"] is JsonValue ic && ic.TryGetValue<bool>(out var isCurrent) ? isCurrent : null;
            await db.SaveChangesAsync(ct);
            return link.HubStatus is not ("deleted");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogDebug(e, "Location-Hub {Hub}: Abfrage fehlgeschlagen", hub.BaseUrl);
            return null;
        }
    }

    /// <summary>Eigene Version beim Hub einer anderen Version der Location unterordnen (historisieren) oder das zurücknehmen
    /// (into = null). Fehlertext oder null.</summary>
    public async Task<string?> HistorizeAsync(LocationHub hub, LocationHubLink link, Guid? into, CancellationToken ct)
    {
        try
        {
            using var response = await Send(hub, HttpMethod.Post, $"v1/datasets/{Dataset}/records/{link.LocationId}/historize",
                JsonContent.Create(new { into, release = into != null }, options: Json), ct);
            var json = await ReadJsonAsync(response, ct);
            if (await HandleAuthErrorAsync(hub, response, json, ct)) return hub.LastError ?? L.T("locationhub.error.noAccess");
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed && json?["error"] == null)
                return L.T("locationhub.historize.notSupported", ("hub", hub.Name));
            if (!response.IsSuccessStatusCode) return $"{hub.Name}: {ErrorText(json)}";
            await RefreshLinkAsync(hub, link, ct);
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return L.T("locationhub.error.namedUnreachable", ("hub", hub.Name), ("error", e.Message));
        }
    }

    // ── Daten ────────────────────────────────────────────────────────────────

    public async Task<string> SiteUrlAsync(CancellationToken ct) =>
        SiteSettings.ResolveSiteUrl(await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct), config["Email:SiteUrl"]).TrimEnd('/');

    /// <summary>Dauerhafte Kennung der Location (LDX-ID): https-Adresse der Instanz mit der GUID, ändert sich nie.</summary>
    public static string LdxId(string siteUrl, Guid locationId) => $"{siteUrl.TrimEnd('/')}/l/{locationId}";

    private Task<Location?> LoadLocationAsync(Guid id, CancellationToken ct) =>
        db.Locations.AsNoTracking()
            .Include(l => l.Links)
            .Include(l => l.Documents)
            .Include(l => l.Areas).ThenInclude(a => a.Rooms)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

    /// <summary>Datei, die geliefert werden soll: Pfad auf der Platte und SHA-256 (für Änderungserkennung und "gibt es schon").</summary>
    public sealed record FileDraft(string Path, string Name, string Sha256);

    /// <summary>Daten für den Hub mit Dateien als <see cref="FileDraft"/> (Kennungen gibt es erst nach dem Hochladen).</summary>
    public sealed record Draft(JsonObject Data, Dictionary<string, FileDraft> Files);

    /// <summary>Baut die Daten nach dem Location-Modell des Hubs (docs/Locations.md im Exchange-Hub-Addon). Platzhalter "file:n"
    /// stehen dort, wo später die Kennung der hochgeladenen Datei hinkommt.</summary>
    public Draft BuildDraft(Location l, string siteUrl)
    {
        var files = new Dictionary<string, FileDraft>();
        string? AddFile(string? path, string name)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            if (!HubFileTypes.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant())) return null;
            var info = new FileInfo(path);
            if (info.Length == 0 || info.Length > 20 * 1024 * 1024) return null;
            var key = "file:" + files.Count;
            using (var s = File.OpenRead(path)) files[key] = new FileDraft(path, name, Convert.ToHexStringLower(SHA256.HashData(s)));
            return key;
        }

        var data = new JsonObject { ["name"] = l.Name.Trim(), ["sourceId"] = LdxId(siteUrl, l.Id) };
        if (!string.IsNullOrWhiteSpace(l.Description)) data["description"] = l.Description.Trim();
        if (!string.IsNullOrWhiteSpace(l.Address)) data["address"] = l.Address.Trim();
        var types = LocationTypeKeys(l.Types);
        if (types.Count > 0) data["locationTypes"] = new JsonArray(types.Select(t => (JsonNode?)t).ToArray());
        if (l.MaxCapacity is > 0) data["maxCapacity"] = l.MaxCapacity;
        if (LocationGeo.Of(l) is { } geo)
        {
            data["lat"] = geo.Lat;
            data["lng"] = geo.Lng;
            data["mapsUrl"] = LocationGeo.GoogleLink(geo.Lat, geo.Lng);
        }
        else if (IsWebUrl(l.GoogleMapsUrl)) data["mapsUrl"] = l.GoogleMapsUrl!.Trim();
        if (What3Words.Normalize(l.What3Words, out _) is { } w3w) data["what3words"] = w3w;

        var links = l.Links.OrderBy(x => x.SortOrder).ThenBy(x => x.Name).Where(x => IsWebUrl(x.Url))
            .Select(x => (JsonNode?)new JsonObject { ["name"] = x.Name, ["url"] = x.Url.Trim(), ["notes"] = x.Notes }).ToArray();
        if (links.Length > 0) data["links"] = new JsonArray(links);

        var docs = new JsonArray();
        // Nur mit Lizenz und Urheber (oder KI-Kennzeichen): sonst darf der Hub die Datei nicht weitergeben
        foreach (var d in l.Documents.OrderBy(d => d.UploadedAt).Where(d => LocationFileRights.Shareable(d.License, d.Author, d.AiGenerated)))
            if (AddFile(d.StoredPath, d.FileName) is { } key) docs.Add(Rights(new JsonObject { ["fileId"] = key, ["name"] = d.FileName }, d.License, d.Author, d.AiGenerated));
        if (docs.Count > 0) data["documents"] = docs;

        var areas = new JsonArray();
        foreach (var a in l.Areas.OrderBy(a => a.SortOrder).ThenBy(a => a.Name))
        {
            var area = new JsonObject { ["name"] = a.Name };
            if (LocationFileRights.Shareable(a.FloorPlanLicense, a.FloorPlanAuthor, a.FloorPlanAiGenerated)
                && AddFile(UploadPath(a.BackgroundImageUrl), L.In(Languages.Default, "locationhub.push.floorPlanFileName", ("area", a.Name))) is { } key)
                area["floorPlan"] = Rights(new JsonObject { ["fileId"] = key }, a.FloorPlanLicense, a.FloorPlanAuthor, a.FloorPlanAiGenerated);
            area["rooms"] = new JsonArray(a.Rooms.OrderBy(r => r.SortOrder).ThenBy(r => r.Name).Select(r =>
            {
                var room = new JsonObject { ["name"] = r.Name, ["capacity"] = r.Capacity };
                if (!string.IsNullOrWhiteSpace(r.Notes)) room["notes"] = r.Notes.Trim();
                return (JsonNode?)room;
            }).ToArray());
            areas.Add(area);
        }
        if (areas.Count > 0) data["areas"] = areas;
        data["sourceUpdatedAt"] = DateTime.SpecifyKind(l.UpdatedAt, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        return new Draft(data, files);
    }

    private static JsonObject Rights(JsonObject file, string? license, string? author, bool ai)
    {
        file["license"] = license;
        if (!string.IsNullOrWhiteSpace(author)) file["author"] = author.Trim();
        if (ai) file["aiGenerated"] = true;
        return file;
    }

    /// <summary>Bitmaske der Location-Arten → Schlüssel des Hubs (vorläufig, bis LDX 0.1 vorliegt).</summary>
    public static List<string> LocationTypeKeys(LocationType types)
    {
        var keys = new List<string>();
        if (types.HasFlag(LocationType.Burg)) keys.Add("castle");
        if (types.HasFlag(LocationType.Herberge)) keys.Add("hostel");
        if (types.HasFlag(LocationType.Zeltplatz)) keys.Add("campsite");
        if (types.HasFlag(LocationType.Hüttendorf)) keys.Add("cabin_village");
        if (types.HasFlag(LocationType.Sonstiges)) keys.Add("other");
        return keys;
    }

    /// <summary>Hash über Daten und Dateiinhalte: gleich = nichts zu liefern. Der Zeitpunkt allein ist keine Änderung.</summary>
    public static string Hash(Draft draft)
    {
        var data = (JsonObject)draft.Data.DeepClone();
        data.Remove("sourceUpdatedAt");
        var sb = new StringBuilder(data.ToJsonString());
        foreach (var (key, f) in draft.Files.OrderBy(f => f.Key, StringComparer.Ordinal)) sb.Append('\n').Append(key).Append('=').Append(f.Sha256);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>Datei zu einer /uploads/-Adresse; null bei anderen Adressen.</summary>
    public string? UploadPath(string? relativeUrl)
    {
        if (string.IsNullOrEmpty(relativeUrl) || !relativeUrl.StartsWith("/uploads/", StringComparison.Ordinal) || relativeUrl.Contains("..")) return null;
        var root = config["UploadsPath"] ?? System.IO.Path.Combine(AppContext.BaseDirectory, "uploads");
        return System.IO.Path.Combine(root, relativeUrl["/uploads/".Length..].Replace('/', System.IO.Path.DirectorySeparatorChar));
    }

    private static bool IsWebUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    /// <summary>Lädt die Dateien hoch (oder findet sie per SHA-256 schon vor) und setzt ihre Kennungen ein.</summary>
    private async Task<JsonObject> ResolveFilesAsync(LocationHub hub, Draft draft, CancellationToken ct)
    {
        var ids = new Dictionary<string, string>();
        foreach (var (key, f) in draft.Files)
        {
            using (var check = await Send(hub, HttpMethod.Get, $"v1/files/by-hash/{f.Sha256}", null, ct))
            {
                if (check.IsSuccessStatusCode && (await ReadJsonAsync(check, ct))?["fileId"]?.GetValue<string>() is { } existing)
                {
                    ids[key] = existing;
                    continue;
                }
            }
            using var form = new MultipartFormDataContent();
            var bytes = await File.ReadAllBytesAsync(f.Path, ct);
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "file", SafeFileName(f.Name, f.Path));
            using var response = await Send(hub, HttpMethod.Post, "v1/files", form, ct);
            var json = await ReadJsonAsync(response, ct);
            if (response.IsSuccessStatusCode && json?["fileId"]?.GetValue<string>() is { } id) ids[key] = id;
            else logger.LogInformation("Location-Hub {Hub}: Datei {Name} nicht angenommen: {Error}", hub.BaseUrl, f.Name, ErrorText(json));
        }

        var data = (JsonObject)draft.Data.DeepClone();
        // Platzhalter ersetzen; nicht angenommene Dateien fallen weg
        if (data["documents"] is JsonArray docs)
        {
            foreach (var d in docs.OfType<JsonObject>().ToList())
                if (ids.TryGetValue(d["fileId"]!.GetValue<string>(), out var id)) d["fileId"] = id; else docs.Remove(d);
            if (docs.Count == 0) data.Remove("documents");
        }
        if (data["areas"] is JsonArray areas)
            foreach (var a in areas.OfType<JsonObject>())
                if (a["floorPlan"] is JsonObject fp)
                {
                    if (ids.TryGetValue(fp["fileId"]!.GetValue<string>(), out var id)) fp["fileId"] = id; else a.Remove("floorPlan");
                }
        return data;
    }

    private static string SafeFileName(string name, string path)
    {
        var ext = System.IO.Path.GetExtension(path);
        var clean = new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.').ToArray()).Trim();
        if (clean.Length == 0) clean = "datei";
        if (!clean.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) clean += ext;
        return clean.Length > 120 ? clean[^120..] : clean;
    }

    // ── HTTP ─────────────────────────────────────────────────────────────────

    private HttpClient Client() => httpFactory.CreateClient(HttpClientName);

    public static string Url(LocationHub hub, string path) => $"{hub.BaseUrl.TrimEnd('/')}/api/exchange-hub/{path}";

    public Task<HttpResponseMessage> Send(LocationHub hub, HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        var request = new HttpRequestMessage(method, Url(hub, path)) { Content = content };
        if (ApiKeyOf(hub) is { } key)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return Client().SendAsync(request, ct);
    }

    public static async Task<JsonNode?> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(text) || text[0] is not ('{' or '[')) return null;
        try { return JsonNode.Parse(text); } catch (JsonException) { return null; }
    }

    public static string ErrorText(JsonNode? json) =>
        json is JsonObject o && o["error"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : L.T("locationhub.error.noErrorText");

    private static string HubResponds(HttpResponseMessage response, JsonNode? json) =>
        L.T("locationhub.error.hubResponds", ("status", (int)response.StatusCode), ("error", ErrorText(json)));

    /// <summary>401/403-pending ändern den Zugang: Hub-Status nachziehen. true = kein Zugang.</summary>
    public async Task<bool> HandleAuthErrorAsync(LocationHub hub, HttpResponseMessage response, JsonNode? json, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            hub.Status = LocationHubStatus.Rejected;
            hub.LastError = KeyRejectedError;
            await db.SaveChangesAsync(ct);
            return true;
        }
        if (response.StatusCode == HttpStatusCode.Forbidden && json?["pending"]?.GetValue<bool>() == true)
        {
            hub.Status = LocationHubStatus.Pending;
            await db.SaveChangesAsync(ct);
            return true;
        }
        return false;
    }

    private async Task Retry(LocationHubLink link, string error, CancellationToken ct)
    {
        link.Attempts++;
        link.LastError = error.Length > 1000 ? error[..1000] : error;
        // 2, 4, 8 … Minuten, höchstens 6 Stunden
        link.NextAttemptAt = DateTime.UtcNow.AddMinutes(Math.Min(360, Math.Pow(2, Math.Min(link.Attempts, 9))));
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> Fail(LocationHub hub, string error, CancellationToken ct)
    {
        hub.LastError = error.Length > 1000 ? error[..1000] : error;
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Location-Hub {Hub}: {Error}", hub.BaseUrl, hub.LastError);
        return false;
    }
}

/// <summary>Weckt den Hintergrundlauf sofort nach einer Änderung (statt bis zu einer Minute zu warten).</summary>
public class LocationHubSignal
{
    private readonly Channel<bool> channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Wake() => channel.Writer.TryWrite(true);

    public async Task WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await channel.Reader.ReadAsync(cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }
}

/// <summary>Liefert im Hintergrund: nach jeder Änderung sofort (mit kurzer Wartezeit zum Sammeln), sonst einmal pro Minute.</summary>
public class LocationHubWorker(IServiceScopeFactory scopes, LocationHubSignal signal, IConfiguration config, ILogger<LocationHubWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("LocationHubs:Worker", true)) return;
        try { await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); } catch (OperationCanceledException) { return; }
        var seeded = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sync = scope.ServiceProvider.GetRequiredService<LocationHubSync>();
                if (!seeded) { await sync.EnsureDefaultHubAsync(stoppingToken); seeded = true; }
                await sync.ProcessAsync(stoppingToken);
                await sync.RefreshVariantsAsync(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<LocationHubPull>().RefreshPulledAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "Location-Hub: Hintergrundlauf fehlgeschlagen");
            }
            await signal.WaitAsync(TimeSpan.FromMinutes(1), stoppingToken);
            // Mehrere Änderungen kurz hintereinander (Raum anlegen, Raum anlegen …) in einem Lauf liefern
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
