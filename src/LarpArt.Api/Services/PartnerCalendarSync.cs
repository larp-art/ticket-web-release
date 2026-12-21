using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>Ein Termin, wie ihn der Partner-Kalender erwartet (Push-API der Hexer-Charta ab 1.2.0).</summary>
public record PartnerCalendarItem(string ExternalId, string Title, string? Subtitle, string? ShortDescription, string RegistrationUrl,
    string StartDate, string EndDate, bool IsCharta)
{
    /// <summary>Derselbe Termin im LDX-Format (<see cref="LdxEvents"/>). Steht nicht bei den bisherigen Feldern, sondern im Teil
    /// <c>ldx</c> des Aufrufs.</summary>
    [JsonIgnore] public JsonObject? Ldx { get; init; }
}

/// <summary>
/// Meldet Events an Partner-Kalender (<see cref="PartnerCalendar"/>), z.B. den Kalender der Hexer-Charta. Gemeldet wird immer
/// die vollständige Liste mit <c>replaceAll</c>: veröffentlichte, nicht geheime Events mit dem Haken „Im Partner-Kalender zeigen“,
/// die nicht länger als <see cref="KeepPastDays"/> Tage vorbei sind. Was nicht mehr dabei ist (Haken weg, versteckt, gelöscht),
/// entfernt der Partner. Ein abgeschaltetes Ziel bekommt einmal eine leere Liste und danach nichts mehr.
///
/// Format: Jeder Aufruf trägt die Termine zweimal, in den bisherigen Feldern (<c>events</c>, Hexer-Charta 1.2.0 bis 1.4.x) und
/// daneben als LDX-Dokument (<c>ldx</c>, Abbildung in <see cref="LdxEvents"/>). Ältere Empfänger überlesen den Teil <c>ldx</c>,
/// neuere (Hexer-Charta ab 1.5.0) erkennen ihn an der Formatkennung und nehmen ihn. Abschalten: <c>PartnerCalendars:Ldx=false</c>.
///
/// Ablauf: Der <see cref="PartnerCalendarWorker"/> baut jede Minute die Liste und sendet, wenn sie sich seit dem letzten
/// erfolgreichen Abgleich geändert hat; nach dem Speichern eines Events sofort (<see cref="PartnerCalendarSignal"/>). Einmal pro
/// Stunde wird auch unverändert gesendet, damit beim Partner gelöschte Termine zurückkommen.
/// </summary>
public class PartnerCalendarSync(
    AppDbContext db,
    IHttpClientFactory httpFactory,
    IDataProtectionProvider dataProtection,
    IConfiguration config,
    ILogger<PartnerCalendarSync> logger)
{
    public const string HttpClientName = "partner-calendar";
    public const string PushPath = "/api/hexer-charta/calendar/push";
    public const string KeyHeader = "X-Charta-Key";
    public const int TitleMax = 150, DescriptionMax = 600, MaxItems = 500;
    /// <summary>Kennung dieses Empfängers für tooleigene Angaben im LDX-Teil (<c>ext.hexerCharta</c>).</summary>
    public const string LdxExtension = "hexerCharta";
    /// <summary>Größer darf ein Aufruf nicht werden (der Empfänger nimmt 1 MB an): Sonst geht er ohne den LDX-Teil raus.</summary>
    public const int MaxBodyBytes = 900_000;
    /// <summary>Vergangene Events so lange weiter melden (Tage nach dem Ende).</summary>
    public const int KeepPastDays = 90;
    public static readonly TimeSpan FullResync = TimeSpan.FromHours(1);

    private IDataProtector Protector => dataProtection.CreateProtector(PartnerCalendar.ApiKeyProtectorPurpose);

    // ── Schlüssel und Adresse ────────────────────────────────────────────────

    public string? ApiKeyOf(PartnerCalendar target)
    {
        if (target.ApiKeyProtected == null) return null;
        try { return Protector.Unprotect(target.ApiKeyProtected); }
        catch (CryptographicException) { return null; }
    }

    public string? KeyHint(PartnerCalendar target) => ApiKeyOf(target) is { } k ? k[..Math.Min(8, k.Length)] + "…" : null;

    /// <summary>Schlüssel setzen oder entfernen (null). Speichert selbst und stößt einen neuen Abgleich an.</summary>
    public async Task SetApiKeyAsync(PartnerCalendar target, string? key, CancellationToken ct)
    {
        target.ApiKeyProtected = key == null ? null : Protector.Protect(key.Trim());
        target.Status = PartnerCalendarStatus.New;
        target.LastError = null;
        target.LastPayloadHash = null;
        target.NextAttemptAt = null;
        target.Attempts = 0;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Format eines Schlüssels prüfen; Fehlertext oder null.</summary>
    public static string? CheckKeyFormat(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return L.T("partnercalendar.key.required");
        key = key.Trim();
        if (key.Length is < 16 or > 200 || key.Any(char.IsWhiteSpace)) return L.T("partnercalendar.key.invalidFormat");
        return null;
    }

    /// <summary>Adresse des Partners: nur Schema und Host (https, ohne Pfad).</summary>
    public static (string? Url, string? Error) ParseAddress(string? raw, bool allowHttp)
    {
        var text = (raw ?? "").Trim().TrimEnd('/');
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.UserInfo.Length > 0 || u.AbsolutePath is not ("/" or "")
            || u.Query.Length > 0 || u.Fragment.Length > 0)
            return (null, L.T("partnercalendar.address.format"));
        if (u.Scheme != Uri.UriSchemeHttps && !(allowHttp && u.Scheme == Uri.UriSchemeHttp))
            return (null, L.T("partnercalendar.address.httpsRequired"));
        return (u.GetLeftPart(UriPartial.Authority), null);
    }

    public async Task<string> SiteUrlAsync(CancellationToken ct) =>
        SiteSettings.ResolveSiteUrl(await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct), config["Email:SiteUrl"]).TrimEnd('/');

    // ── Termine ──────────────────────────────────────────────────────────────

    /// <summary>Die Termine, die alle Partner bekommen (sortiert, damit der Hash stabil ist).</summary>
    public async Task<List<PartnerCalendarItem>> BuildItemsAsync(CancellationToken ct)
    {
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]).TrimEnd('/');
        var since = DateTime.UtcNow.Date.AddDays(-KeepPastDays);
        var events = await db.Events.AsNoTracking()
            .Include(e => e.Location)
            .Include(e => e.ParticipantCategories)
            .Where(e => e.InPartnerCalendars && e.IsPublished && !e.IsSecret && e.EndDate >= since)
            .OrderBy(e => e.StartDate).ThenBy(e => e.Id)
            .Take(MaxItems)
            .ToListAsync(ct);

        // Belegte Plätze je Ticketart, für den Zustand der Plätze im LDX-Teil (gezählt wie auf der Eventseite)
        var occupied = new Dictionary<Guid, int>();
        foreach (var applicationEvent in new[] { false, true })
        {
            var ids = events.Where(e => e.IsApplicationEvent == applicationEvent && e.ParticipantCategories.Count > 0).Select(e => e.Id).ToList();
            if (ids.Count == 0) continue;
            var counts = await db.Registrations.Where(r => ids.Contains(r.EventId))
                .Where(ApplicationEvents.OccupiesPlace(applicationEvent))
                .GroupBy(r => r.ParticipantCategoryId)
                .Select(g => new { CategoryId = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            foreach (var c in counts) occupied[c.CategoryId] = c.Count;
        }
        var today = PriceStages.Today();
        return events.Select(e => ToItem(e, siteUrl, settings?.SiteName, occupied, today)).ToList();
    }

    /// <summary><paramref name="occupied"/> (belegte Plätze je Ticketart) gesetzt: Der LDX-Teil nennt auch Plätze und Preis.</summary>
    public static PartnerCalendarItem ToItem(Event e, string siteUrl, string? siteName = null,
        IReadOnlyDictionary<Guid, int>? occupied = null, DateOnly? today = null)
    {
        // Datum wie in Liste und Feed: als Wandzeit gespeichert, nur der Tag zählt
        var start = e.StartDate.Date;
        var end = e.EndDate.Date < start ? start : e.EndDate.Date;
        var subtitle = Cut(e.Subtitle, TitleMax);
        return new PartnerCalendarItem(
            e.Id.ToString(),
            Cut(e.Title, TitleMax) ?? e.Slug,
            subtitle,
            LdxEvents.Excerpt(e.Description, DescriptionMax),
            $"{siteUrl}/events/{Uri.EscapeDataString(e.Slug)}",
            start.ToString("yyyy-MM-dd"),
            end.ToString("yyyy-MM-dd"),
            e.PartnerCalendarCharta)
        {
            Ldx = ToLdx(e, siteUrl, siteName, occupied, today),
        };
    }

    /// <summary>
    /// Der Termin im LDX-Format, dazu die Angaben nur für die Hexer-Charta: das Merkmal „Charta-Termin“ und die Kennung, unter
    /// der sie den Termin bisher führt. So bleibt er beim Wechsel des Formats derselbe (samt „ausgeblendet“ beim Partner).
    /// </summary>
    public static JsonObject ToLdx(Event e, string siteUrl, string? siteName,
        IReadOnlyDictionary<Guid, int>? occupied = null, DateOnly? today = null)
    {
        var ldx = LdxEvents.ToEvent(e, siteUrl, siteName);
        if (occupied != null) LdxEvents.AddOffer(ldx, e, occupied, today ?? PriceStages.Today());
        LdxEvents.SetExtension(ldx, LdxExtension, new JsonObject
        {
            ["externalId"] = e.Id.ToString(),
            ["isCharta"] = e.PartnerCalendarCharta,
        });
        return ldx;
    }

    private static string? Cut(string? text, int max)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Inhalt des Aufrufs: die bisherigen Felder und, wenn gewünscht und alle Termine ihn haben, der LDX-Teil daneben. Wird der
    /// Aufruf damit zu groß, bleibt der LDX-Teil weg; die bisherigen Felder gehen immer vollständig raus.
    /// </summary>
    public static string Body(IReadOnlyList<PartnerCalendarItem> items, bool withLdx = true) => BuildBody(items, withLdx).Json;

    /// <summary>Wie <see cref="Body"/>, dazu die Auskunft, ob der LDX-Teil dabei ist.</summary>
    public static (string Json, bool HasLdx) BuildBody(IReadOnlyList<PartnerCalendarItem> items, bool withLdx)
    {
        if (withLdx && items.All(i => i.Ldx != null))
        {
            // Ein JsonObject kann nur an einer Stelle hängen: je Aufruf eine Kopie
            var ldx = LdxEvents.Document(items.Select(i => (JsonObject)i.Ldx!.DeepClone()));
            var full = JsonSerializer.Serialize(new { replaceAll = true, events = items, ldx }, JsonOptions);
            if (Encoding.UTF8.GetByteCount(full) <= MaxBodyBytes) return (full, true);
        }
        return (JsonSerializer.Serialize(new { replaceAll = true, events = items }, JsonOptions), false);
    }

    public static string Hash(string body) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));

    // ── Abgleich ─────────────────────────────────────────────────────────────

    /// <summary>Alle Ziele abgleichen, die es nötig haben. Liefert die Zahl der gesendeten Aufrufe.</summary>
    public async Task<int> ProcessAsync(CancellationToken ct)
    {
        var targets = await db.PartnerCalendars.OrderBy(t => t.CreatedAt).ToListAsync(ct);
        if (targets.Count == 0) return 0;
        var items = await BuildItemsAsync(ct);
        var sent = 0;
        foreach (var target in targets)
        {
            if (await SyncAsync(target, items, force: false, ct)) sent++;
        }
        return sent;
    }

    /// <summary>Ein Ziel sofort abgleichen (Knopf „Jetzt abgleichen“), auch wenn sich nichts geändert hat.</summary>
    public async Task SyncNowAsync(PartnerCalendar target, CancellationToken ct) =>
        await SyncAsync(target, await BuildItemsAsync(ct), force: true, ct);

    /// <summary>Sendet, wenn nötig. true = es wurde gesendet (mit oder ohne Erfolg).</summary>
    public async Task<bool> SyncAsync(PartnerCalendar target, IReadOnlyList<PartnerCalendarItem> items, bool force, CancellationToken ct)
    {
        var key = ApiKeyOf(target);
        if (key == null) return false;
        var now = DateTime.UtcNow;
        // Abgeschaltet: einmal leere Liste, damit der Partner die Termine entfernt
        var effective = target.Enabled ? items : [];
        var withLdx = config.GetValue("PartnerCalendars:Ldx", true);
        var (body, hasLdx) = BuildBody(effective, withLdx);
        var hash = Hash(body);
        if (!force)
        {
            if (!target.Enabled && (target.LastPushAt == null || target.LastPayloadHash == hash)) return false;
            if (target.NextAttemptAt is { } next && next > now) return false;
            if (target.Status == PartnerCalendarStatus.Active && target.LastPayloadHash == hash
                && target.LastPushAt is { } last && now - last < FullResync) return false;
        }

        if (withLdx && !hasLdx)
            logger.LogWarning("Partner-Kalender {Url}: Aufruf mit {Count} Terminen wäre mit LDX-Teil zu groß, nur die bisherigen Felder gesendet",
                target.BaseUrl, effective.Count);
        target.LastAttemptAt = now;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{target.BaseUrl.TrimEnd('/')}{PushPath}")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Add(KeyHeader, key);
            using var response = await httpFactory.CreateClient(HttpClientName).SendAsync(request, ct);
            var json = await LocationHubSync.ReadJsonAsync(response, ct);
            if (response.IsSuccessStatusCode)
            {
                var errors = json?["errors"] as JsonArray;
                target.Status = PartnerCalendarStatus.Active;
                target.LastError = null;
                target.ItemErrorsJson = errors is { Count: > 0 } ? errors.ToJsonString() : null;
                target.LastPayloadHash = hash;
                target.LastCount = effective.Count;
                target.LastPushAt = now;
                target.Attempts = 0;
                target.NextAttemptAt = null;
            }
            else if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                Fail(target, PartnerCalendarStatus.Rejected, ErrorText(json) ?? L.T("partnercalendar.error.rejected"), now);
            }
            else if (response.StatusCode == HttpStatusCode.NotFound)
            {
                Fail(target, PartnerCalendarStatus.Error, L.T("partnercalendar.error.notFound"), now);
            }
            else
            {
                Fail(target, PartnerCalendarStatus.Error,
                    L.T("partnercalendar.error.status", ("status", (int)response.StatusCode)) + (ErrorText(json) is { } e ? $": {e}" : ""), now);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Partner-Kalender {Url}: nicht erreichbar", target.BaseUrl);
            Fail(target, PartnerCalendarStatus.Error, L.T("partnercalendar.error.unreachable"), now);
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void Fail(PartnerCalendar target, string status, string error, DateTime now)
    {
        target.Status = status;
        target.LastError = error.Length > 1000 ? error[..1000] : error;
        target.Attempts++;
        // 2, 4, 8 … Minuten, höchstens eine Stunde
        target.NextAttemptAt = now.AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(target.Attempts, 6))));
    }

    private static string? ErrorText(JsonNode? json) =>
        json is JsonObject o && o["error"] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}

/// <summary>Weckt den <see cref="PartnerCalendarWorker"/> nach dem Speichern eines Events.</summary>
public class PartnerCalendarSignal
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

/// <summary>Gleicht im Hintergrund ab: nach jeder Änderung an einem Event sofort (mit kurzer Wartezeit), sonst jede Minute.</summary>
public class PartnerCalendarWorker(IServiceScopeFactory scopes, PartnerCalendarSignal signal, IConfiguration config, ILogger<PartnerCalendarWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("PartnerCalendars:Worker", true)) return;
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<PartnerCalendarSync>().ProcessAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "Partner-Kalender: Hintergrundlauf fehlgeschlagen");
            }
            await signal.WaitAsync(TimeSpan.FromMinutes(1), stoppingToken);
            // Mehrere Speichervorgänge kurz hintereinander in einem Lauf melden
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
