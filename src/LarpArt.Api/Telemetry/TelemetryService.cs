using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using LarpArt.Api.Plugins;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts.Licensing;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Telemetry;

/// <summary>
/// Telemetrie an larp-art.eu (Instanz-Addon „Instanzen &amp; Server“, Reiter Telemetrie): jede volle Stunde ein Paket mit den
/// Nutzungszahlen dieser Stunde, angemeldet mit dem signierten Prüf-Token des Lizenzservers (der Lizenzschlüssel selbst geht
/// nicht an larp-art.eu). Ohne Token (kein Schlüssel, noch nie erfolgreich geprüft) wird gepackt, aber nicht gesendet.
/// Nicht angenommene Pakete werden nachgeliefert, höchstens <see cref="MaxBacklog"/> zurück. Klappt das Senden nicht, geht eine
/// kurze Fehlermeldung an den Lizenzserver (höchstens einmal je Stunde), damit dort auffällt, wenn eine Instanz larp-art.eu
/// nicht erreicht. Alle Pakete bleiben <see cref="Retention"/> lang als Log in TelemetryPackages.
/// </summary>
public sealed class TelemetryService(
    IServiceScopeFactory scopeFactory,
    TelemetryRecorder recorder,
    IHttpClientFactory httpFactory,
    IConfiguration config,
    IReadOnlyList<LoadedPlugin> plugins,
    TimeProvider time,
    ILogger<TelemetryService> logger)
{
    public const string HttpClientName = "telemetry";
    public const string DefaultTargetUrl = "https://larp-art.eu";
    public const string IngestPath = "/api/instance-manager/telemetry";
    public const string FailurePath = "/api/telemetry-failure";
    public const int SchemaVersion = 1;

    public static readonly TimeSpan MaxBacklog = TimeSpan.FromDays(30);
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    public static readonly TimeSpan FailureReportInterval = TimeSpan.FromHours(1);
    private const int MaxSendPerRun = 48;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime? _lastFailureReport;

    /// <summary>Ziel der Pakete. Telemetry:Url nur zum Testen (eigener instance-manager), sonst larp-art.eu.</summary>
    public string TargetUrl => (config["Telemetry:Url"] is { Length: > 0 } url ? url : DefaultTargetUrl).TrimEnd('/');

    public static string AppVersion { get; } =
        typeof(TelemetryService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unbekannt";

    /// <summary>Gezähltes aus dem Speicher in die Datenbank schreiben (jede Minute und beim Beenden). Unter derselben Sperre wie
    /// das Packen, damit „Jetzt senden“ keinen Zähler löscht, den gerade jemand erhöht.</summary>
    public async Task FlushAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await FlushCoreAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task FlushCoreAsync(CancellationToken ct)
    {
        var drained = recorder.Drain();
        if (drained.Count == 0) return;
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hours = drained.Keys.Select(k => k.Hour).Distinct().ToList();
            var existing = await db.TelemetryCounters.Where(c => hours.Contains(c.HourStartUtc)).ToListAsync(ct);
            foreach (var ((hour, key), b) in drained)
            {
                var row = existing.FirstOrDefault(c => c.HourStartUtc == hour && c.Key == key);
                if (row == null)
                {
                    row = new TelemetryCounter { HourStartUtc = hour, Key = key };
                    db.TelemetryCounters.Add(row);
                    existing.Add(row);
                }
                row.Count += b.Count;
                if (b.IsDuration && b.Count > 0)
                {
                    row.SumSeconds = (row.SumSeconds ?? 0) + b.Sum;
                    row.MinSeconds = row.MinSeconds is { } min ? Math.Min(min, b.Min) : b.Min;
                    row.MaxSeconds = row.MaxSeconds is { } max ? Math.Max(max, b.Max) : b.Max;
                }
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            recorder.Restore(drained);
            logger.LogWarning(ex, "Telemetrie: Zähler konnten nicht gespeichert werden, nächster Versuch in einer Minute.");
        }
    }

    /// <summary>Ein Durchlauf: speichern, abgeschlossene Stunden packen, Wartendes senden, Altes löschen. Mit
    /// <paramref name="cutNow"/> („Jetzt senden“) wird zusätzlich der laufende Abschnitt bis jetzt gepackt und gesendet; das
    /// nächste Paket beginnt dann hier.</summary>
    public async Task RunAsync(CancellationToken ct, bool cutNow = false)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await FlushCoreAsync(ct);
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await PackAsync(db, ct, cutNow);
            await SendPendingAsync(db, ct);
            await CleanupAsync(db, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Pakete schnüren, lückenlos ab dem Ende des letzten Pakets: für jede abgeschlossene Stunde eines, auch wenn nichts
    /// gezählt wurde (dann ist es das Lebenszeichen der Instanz). Wurde eine Stunde schon angeschnitten („Jetzt senden“), deckt
    /// ihr Paket nur noch den Rest ab. Mit <paramref name="cutNow"/> kommt der laufende Abschnitt bis jetzt dazu. Beim ersten Mal
    /// beginnt es mit der ältesten gezählten Stunde, sonst mit der Stunde vor der aktuellen.</summary>
    public async Task PackAsync(AppDbContext db, CancellationToken ct, bool cutNow = false)
    {
        var current = recorder.CurrentHour;
        var nowUtc = time.GetUtcNow().UtcDateTime;
        // Auf volle Sekunden: Grenzen müssen beim Lesen aus der Datenbank und in larp-art.eu exakt gleich bleiben
        var now = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        var lastEnd = await db.TelemetryPackages.MaxAsync(p => (DateTime?)p.PeriodEndUtc, ct);
        var previous = current.AddHours(-1);
        DateTime from;
        if (lastEnd is { } end)
        {
            from = DateTime.SpecifyKind(end, DateTimeKind.Utc);
        }
        else
        {
            var oldestCounter = await db.TelemetryCounters.Where(c => c.HourStartUtc < current).MinAsync(c => (DateTime?)c.HourStartUtc, ct);
            from = oldestCounter is { } oldest && oldest < previous ? DateTime.SpecifyKind(oldest, DateTimeKind.Utc) : previous;
        }
        var earliest = current - MaxBacklog;
        if (from < earliest) from = earliest;

        var counters = await db.TelemetryCounters.Where(c => c.HourStartUtc <= current).ToListAsync(ct);
        var installed = InstalledAddons();
        var domain = config["Licensing:Domain"] ?? "";
        var packed = new List<TelemetryCounter>();

        void Pack(DateTime start, DateTime stop)
        {
            var hour = TelemetryRecorder.HourOf(start);
            var rows = counters.Where(c => c.HourStartUtc == hour).ToList();
            packed.AddRange(rows);
            db.TelemetryPackages.Add(new TelemetryPackage
            {
                HourStartUtc = hour,
                PeriodStartUtc = start,
                PeriodEndUtc = stop,
                CreatedAt = nowUtc,
                PayloadJson = BuildPayload(hour, start, stop, rows, domain, installed).ToJsonString(),
            });
        }

        var t = from;
        while (t < current)
        {
            var stop = TelemetryRecorder.HourOf(t).AddHours(1);
            Pack(t, stop);
            t = stop;
        }
        if (cutNow && now - t >= TimeSpan.FromSeconds(1)) Pack(t, now);

        // Gezähltes, das in ein Paket gewandert ist (oder älter als das Nachliefer-Fenster ist), wird nicht mehr gebraucht
        db.TelemetryCounters.RemoveRange(packed.Concat(counters.Where(c => c.HourStartUtc < TelemetryRecorder.HourOf(from))).Distinct());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Geladene Addons mit Version: aus dem Paket (wie unter Admin → Addons), sonst aus dem Dock-Eintrag, sonst aus der
    /// Assembly, außer die steht auf dem Platzhalter 1.0.0 (Addons setzen ihre Version im Paket, nicht in der Projektdatei).</summary>
    public IReadOnlyList<(string Key, string? Version)> InstalledAddons()
    {
        Dictionary<string, string?> packaged = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var scope = scopeFactory.CreateScope();
            if (scope.ServiceProvider.GetService<AddonUpdateService>() is { } updates)
                foreach (var a in updates.Installer.Installed())
                    if (a.Version != null) packaged[a.Key] = a.Version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logger.LogDebug(ex, "Telemetrie: Addon-Pakete nicht lesbar, Versionen aus den Assemblies.");
        }
        return plugins
            .Select(p => (p.Module.Key, packaged.GetValueOrDefault(p.Module.Key) ?? p.Dock.Version ?? AssemblyVersion(p.Assembly)))
            .OrderBy(a => a.Key, StringComparer.Ordinal)
            .ToList();
    }

    private static string? AssemblyVersion(Assembly assembly)
    {
        var v = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (v == null) return null;
        var plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];
        return v is "1.0.0" or "1.0.0.0" ? null : v;
    }

    public static JsonObject BuildPayload(DateTime hour, DateTime periodStart, DateTime periodEnd, IReadOnlyList<TelemetryCounter> rows,
        string domain, IReadOnlyList<(string Key, string? Version)> installed)
    {
        var counters = new JsonObject();
        var durations = new JsonObject();
        var addons = new JsonObject();
        foreach (var row in rows.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            if (row.Key.StartsWith(TelemetryKeys.AddonPrefix, StringComparison.Ordinal))
                addons[row.Key[TelemetryKeys.AddonPrefix.Length..]] = row.Count;
            else if (row.Key.StartsWith(TelemetryKeys.DurationPrefix, StringComparison.Ordinal))
                durations[row.Key[TelemetryKeys.DurationPrefix.Length..]] = new JsonObject
                {
                    ["count"] = row.Count,
                    ["sumSeconds"] = row.SumSeconds ?? 0,
                    ["minSeconds"] = row.MinSeconds ?? 0,
                    ["maxSeconds"] = row.MaxSeconds ?? 0,
                };
            else
                counters[row.Key] = row.Count;
        }
        return new JsonObject
        {
            ["schema"] = SchemaVersion,
            ["product"] = "larp-art-web",
            ["version"] = AppVersion,
            ["domain"] = domain,
            ["hourStartUtc"] = Iso(hour),
            ["periodStartUtc"] = Iso(periodStart),
            ["periodEndUtc"] = Iso(periodEnd),
            ["counters"] = counters,
            ["durations"] = durations,
            ["addonUsage"] = addons,
            ["installedAddons"] = new JsonArray(installed
                .Select(a => (JsonNode)new JsonObject { ["key"] = a.Key, ["version"] = a.Version })
                .ToArray()),
        };
    }

    private async Task SendPendingAsync(AppDbContext db, CancellationToken ct)
    {
        var pending = await db.TelemetryPackages
            .Where(p => p.Status == TelemetryPackageStatus.Pending)
            .OrderBy(p => p.PeriodStartUtc)
            .Take(MaxSendPerRun)
            .ToListAsync(ct);
        if (pending.Count == 0) return;

        var now = time.GetUtcNow().UtcDateTime;
        var token = await SignedTokenAsync(db, ct);
        if (token == null)
        {
            foreach (var p in pending) p.LastError = L.T("admin.telemetry.notSentNoLicense");
            await db.SaveChangesAsync(ct);
            return;
        }

        var http = httpFactory.CreateClient(HttpClientName);
        string? failure = null;
        foreach (var p in pending)
        {
            p.Attempts++;
            p.LastAttemptAt = now;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, TargetUrl + IngestPath)
                {
                    Content = new StringContent(p.PayloadJson, System.Text.Encoding.UTF8, "application/json"),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await http.SendAsync(request, ct);
                if (response.IsSuccessStatusCode)
                {
                    p.Status = TelemetryPackageStatus.Sent;
                    p.SentAt = now;
                    p.LastError = null;
                    continue;
                }
                failure = L.T("admin.telemetry.serverAnswered", ("status", (int)response.StatusCode), ("reason", response.ReasonPhrase));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                failure = L.T("admin.telemetry.serverUnreachable", ("message", ex.Message));
            }
            p.LastError = Truncate(failure, 500);
            // Der Rest wartet auf den nächsten Durchlauf (Reihenfolge bleibt erhalten, kein Dauerfeuer bei Ausfall)
            break;
        }
        await db.SaveChangesAsync(ct);

        if (failure != null)
        {
            logger.LogWarning("Telemetrie: Senden an {Url} fehlgeschlagen ({Error}).", TargetUrl, failure);
            await ReportFailureAsync(db, failure, ct);
        }
    }

    /// <summary>Kurze Fehlermeldung an den Lizenzserver (nur Zeitpunkt, Anzahl wartender Pakete und Fehlertext), angemeldet
    /// mit dem Lizenzschlüssel wie die Prüfung selbst. Scheitert auch das, bleibt es beim Log-Eintrag.</summary>
    private async Task ReportFailureAsync(AppDbContext db, string error, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (_lastFailureReport is { } last && now - last < FailureReportInterval) return;
        var key = LicenseKeySettings.Clean(config["Licensing:Key"]);
        if (key == null) return;

        var pendingQuery = db.TelemetryPackages.Where(p => p.Status == TelemetryPackageStatus.Pending);
        var body = new
        {
            licenseKey = key,
            domain = config["Licensing:Domain"] ?? "",
            failingSince = await pendingQuery.MinAsync(p => (DateTime?)p.HourStartUtc, ct),
            pendingPackages = await pendingQuery.CountAsync(ct),
            error = Truncate(error, 300),
            target = TargetUrl,
            version = AppVersion,
        };
        var http = httpFactory.CreateClient(HttpClientName);
        foreach (var baseUrl in LicenseTrust.BaseUrls(config))
        {
            try
            {
                using var response = await http.PostAsJsonAsync(baseUrl.TrimEnd('/') + FailurePath, body, ct);
                if (response.IsSuccessStatusCode)
                {
                    _lastFailureReport = now;
                    return;
                }
                logger.LogWarning("Telemetrie: Fehlermeldung an {Url} abgelehnt ({Status}).", baseUrl, (int)response.StatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Telemetrie: Fehlermeldung an {Url} nicht möglich ({Error}).", baseUrl, ex.Message);
            }
        }
    }

    private async Task CleanupAsync(AppDbContext db, CancellationToken ct)
    {
        var cutoff = time.GetUtcNow().UtcDateTime - Retention;
        var old = await db.TelemetryPackages.Where(p => p.HourStartUtc < cutoff).ToListAsync(ct);
        // Wartendes, das älter als das Nachliefer-Fenster ist, wird nicht mehr gesendet (larp-art.eu nimmt es auch nicht mehr an)
        var backlogCutoff = time.GetUtcNow().UtcDateTime - MaxBacklog;
        var expired = await db.TelemetryPackages
            .Where(p => p.Status == TelemetryPackageStatus.Pending && p.HourStartUtc < backlogCutoff && p.HourStartUtc >= cutoff)
            .ToListAsync(ct);
        foreach (var p in expired)
        {
            p.Status = TelemetryPackageStatus.Expired;
            p.LastError ??= L.T("admin.telemetry.tooOld");
        }
        if (old.Count == 0 && expired.Count == 0) return;
        db.TelemetryPackages.RemoveRange(old);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Das zuletzt gespeicherte Prüf-Token (SiteSettings.LicenseSnapshotJson, geschrieben von LicenseGuard). Auch ein
    /// abgelaufenes Token wird gesendet: larp-art.eu prüft die Signatur und markiert die Instanz dann als „Lizenz abgelaufen“.</summary>
    public static async Task<string?> SignedTokenAsync(AppDbContext db, CancellationToken ct)
    {
        var json = await db.SiteSettings.AsNoTracking().Select(s => s.LicenseSnapshotJson).FirstOrDefaultAsync(s => s != null, ct);
        return TokenFromSnapshot(json);
    }

    public static string? TokenFromSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("SignedToken", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } s
                ? s : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Iso(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    private static string? Truncate(string? s, int max) => s == null || s.Length <= max ? s : s[..max];
}
