using System.Diagnostics;
using System.Text.Json;
using LarpArt.PluginContracts.Licensing;
using LarpArt.PluginContracts.Packages;
using Npgsql;
using LarpArt.Localization;

namespace LarpArt.Api.Plugins;

// Automatische Addon-Installation (Pakete vom Lizenzserver, Format und Prüfung in LarpArt.PluginContracts.Packages):
//   1. AddonUpdateService holt freigeschaltete Addons, die fehlen oder neuer sind, und legt sie geprüft in plugins/.bereit ab.
//   2. Neustart nachts (AddonUpdateWorker, Addons:RestartTime) oder per Knopf unter Einstellungen → Addons, auch wenn sich nur
//      die Freischaltung eines installierten Addons geändert hat (AddonActivation.cs).
//   3. AddonStartup sichert beim Start die Datenbank (pg_dump) und setzt die wartenden Pakete ein, bevor PluginLoader lädt.
// Zustand für die Anzeige in plugins/.status.json (keine Migration), Sicherungen in plugins/.sicherung.

/// <summary>Einstellungen aus der Konfiguration (Abschnitt "Addons").</summary>
public sealed class AddonUpdateOptions
{
    public const string Host = "web";

    public required string PluginsPath { get; init; }
    /// <summary>Addons:AutoUpdate (Standard an): selbst nachsehen und nachts neu starten. Aus = nur per Knopf.</summary>
    public bool AutoUpdate { get; init; } = true;
    /// <summary>Addons:RestartTime (Standard 03:30, Ortszeit Addons:TimeZone): Neustart, wenn ein Paket wartet.</summary>
    public TimeOnly RestartTime { get; init; } = new(3, 30);
    public string TimeZone { get; init; } = "Europe/Berlin";
    /// <summary>Addons:BackupBeforeApply (Standard an): ohne gelungene Sicherung wird nichts eingesetzt.</summary>
    public bool BackupBeforeApply { get; init; } = true;
    /// <summary>Addons:BackupPath, Standard plugins/.sicherung. Die letzten <see cref="KeepBackups"/> bleiben liegen.</summary>
    public required string BackupPath { get; init; }
    public int KeepBackups { get; init; } = 3;
    /// <summary>Addons:RequireSignature: nur noch signierte Pakete laden (von Hand abgelegte Addons fallen dann weg).</summary>
    public bool RequireSignature { get; init; }
    /// <summary>Addons:CheckMinutes (Standard 360): so oft beim Lizenzserver nachsehen, 1 bis 1440 Minuten.</summary>
    public TimeSpan CheckInterval { get; init; } = TimeSpan.FromHours(6);
    /// <summary>
    /// Addons:ApplyImmediately (Standard aus): Wartet ein Paket, gleich neu starten statt nachts. Gedacht für das Testsystem, zusammen
    /// mit einem kurzen Addons:CheckMinutes; produktive Instanzen bleiben beim nächtlichen Neustart. Wartet nach einem Sofort-Neustart
    /// noch genau dasselbe (Paket gescheitert, Sicherung fehlgeschlagen), bleibt es bei der Nacht, damit kein Neustart den nächsten jagt.
    /// </summary>
    public bool ApplyImmediately { get; init; }
    /// <summary>So lange nach dem geplanten Zeitpunkt darf der nächtliche Neustart noch kommen.</summary>
    public static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(15);

    public static AddonUpdateOptions From(IConfiguration config, string pluginsPath) => new()
    {
        PluginsPath = pluginsPath,
        AutoUpdate = config.GetValue("Addons:AutoUpdate", true),
        RestartTime = TimeOnly.TryParse(config["Addons:RestartTime"], out var t) ? t : new TimeOnly(3, 30),
        TimeZone = config["Addons:TimeZone"] is { Length: > 0 } tz ? tz : "Europe/Berlin",
        BackupBeforeApply = config.GetValue("Addons:BackupBeforeApply", true),
        BackupPath = config["Addons:BackupPath"] is { Length: > 0 } b ? b : Path.Combine(pluginsPath, ".sicherung"),
        RequireSignature = config.GetValue("Addons:RequireSignature", false),
        CheckInterval = TimeSpan.FromMinutes(Math.Clamp(config.GetValue("Addons:CheckMinutes", 360), 1, 1440)),
        ApplyImmediately = config.GetValue("Addons:ApplyImmediately", false),
    };

    /// <summary>Liegt <paramref name="localNow"/> im Fenster für den nächtlichen Neustart?</summary>
    public bool InRestartWindow(DateTime localNow)
    {
        var start = localNow.Date + RestartTime.ToTimeSpan();
        // Fenster über Mitternacht (z. B. 23:55): auch der Beginn von gestern zählt
        return (localNow >= start && localNow < start + RestartWindow)
            || (localNow >= start.AddDays(-1) && localNow < start.AddDays(-1) + RestartWindow);
    }

    public DateTime LocalNow(DateTime utcNow)
    {
        try { return TimeZoneInfo.ConvertTimeFromUtc(utcNow, TimeZoneInfo.FindSystemTimeZoneById(TimeZone)); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return utcNow; }
    }

    /// <summary>
    /// Vertrauenswürdige Paketschlüssel: fest in plugin-contracts. Nur in der Entwicklungsumgebung zusätzlich ein Testschlüssel aus
    /// Addons:DevTrustedKeyFile (für den Ende-zu-Ende-Test mit eigenem Lizenzserver).
    /// </summary>
    public static AddonPackageVerifier CreateVerifier(IConfiguration config, IHostEnvironment env)
    {
        var keys = AddonPackages.TrustedPublicKeysPem.ToList();
        if (env.IsDevelopment() && config["Addons:DevTrustedKeyFile"] is { Length: > 0 } file && File.Exists(file))
            keys.Add(File.ReadAllText(file));
        return new AddonPackageVerifier(keys);
    }
}

public sealed record AddonAppliedEntry(string Key, string Version, string? PreviousVersion);
public sealed record AddonBackupInfo(DateTime AtUtc, string? FileName, string? Error);

/// <summary>Zustand für die Anzeige (plugins/.status.json). Alles hier ist nur Anzeige, nichts davon entscheidet über das Laden.</summary>
public sealed class AddonUpdateStatus
{
    public DateTime? LastCheckUtc { get; set; }
    public string? LastCheckError { get; set; }
    public List<AvailableAddon> Available { get; set; } = [];
    public Dictionary<string, string> DownloadErrors { get; set; } = [];
    public DateTime? LastApplyUtc { get; set; }
    public List<AddonAppliedEntry> LastApplied { get; set; } = [];
    public Dictionary<string, string> ApplyErrors { get; set; } = [];
    public AddonBackupInfo? LastBackup { get; set; }
    /// <summary>Werden nicht automatisch aktualisiert (nach dem Zurückholen der vorigen Version), bis ein Admin sie freigibt.</summary>
    public List<string> Held { get; set; } = [];
    /// <summary>Wofür zuletzt sofort neu gestartet wurde (Addons:ApplyImmediately, siehe <see cref="AddonUpdateService.PendingSignature"/>).
    /// Wartet danach genau dasselbe noch, bleibt es bei der Nacht: kein Neustart im Kreis.</summary>
    public string? LastImmediateRestart { get; set; }
}

/// <summary>Liest und schreibt plugins/.status.json (atomar über eine Zwischendatei).</summary>
public sealed class AddonUpdateStore(string pluginsPath)
{
    public const string FileName = ".status.json";
    public const string InstanceFileName = ".instanz";
    private static readonly Lock Gate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private string PathName => Path.Combine(pluginsPath, FileName);

    public AddonUpdateStatus Read()
    {
        lock (Gate) return ReadUnlocked();
    }

    public AddonUpdateStatus Update(Action<AddonUpdateStatus> change)
    {
        lock (Gate)
        {
            var status = ReadUnlocked();
            change(status);
            Directory.CreateDirectory(pluginsPath);
            var temp = PathName + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(status, Json));
            File.Move(temp, PathName, overwrite: true);
            return status;
        }
    }

    private AddonUpdateStatus ReadUnlocked()
    {
        try { return File.Exists(PathName) ? JsonSerializer.Deserialize<AddonUpdateStatus>(File.ReadAllText(PathName), Json) ?? new() : new(); }
        catch (Exception ex) when (ex is JsonException or IOException) { return new(); }
    }

    /// <summary>
    /// Gehört der Plugin-Ordner dieser Instanz? Die erste Instanz trägt ihre Domain in plugins/.instanz ein. Steht dort eine andere
    /// (zwei Instanzen teilen sich denselben Ordner, z. B. ohne eigenes PLUGINS_DIR), holt diese Instanz nichts — sonst würde sie
    /// der anderen Addons nach ihrer eigenen Lizenz einspielen. Rückgabe: die fremde Domain, sonst null.
    /// </summary>
    public string? ForeignInstance(string domain)
    {
        var path = Path.Combine(pluginsPath, InstanceFileName);
        lock (Gate)
        {
            if (File.Exists(path))
            {
                var owner = File.ReadAllText(path).Trim();
                return string.Equals(owner, domain, StringComparison.OrdinalIgnoreCase) || owner.Length == 0 ? null : owner;
            }
            Directory.CreateDirectory(pluginsPath);
            File.WriteAllText(path, domain);
            return null;
        }
    }

    /// <summary>Ordner für diese Instanz übernehmen (z. B. nach einem Domainwechsel).</summary>
    public void ClaimInstance(string domain)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(pluginsPath);
            File.WriteAllText(Path.Combine(pluginsPath, InstanceFileName), domain);
        }
    }

    /// <summary>Kann die API in den Plugin-Ordner schreiben? (Compose-Dateien vor dieser Funktion banden ihn mit :ro ein.)</summary>
    public bool Writable()
    {
        try
        {
            Directory.CreateDirectory(pluginsPath);
            var probe = Path.Combine(pluginsPath, ".schreibprobe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Sicherung der Datenbank mit pg_dump (Image enthält postgresql-client), Format custom, die neuesten bleiben liegen.</summary>
public static class AddonDatabaseBackup
{
    public static async Task<AddonBackupInfo> RunAsync(string connectionString, string folder, int keep, ILogger logger,
        CancellationToken ct = default)
    {
        var at = DateTime.UtcNow;
        try
        {
            var csb = new NpgsqlConnectionStringBuilder(connectionString);
            // Die Sicherung enthält die ganze Datenbank: Ordner nur für den Besitzer (0700), Datei 0600. Teilen sich mehrere
            // Instanzen einen plugins-Ordner, trägt der Name die Datenbank, damit keine die Sicherungen einer anderen aufräumt.
            CreatePrivateDirectory(folder);
            var prefix = $"vor-addon-update-{SafeName(csb.Database)}-";
            var name = $"{prefix}{at:yyyyMMdd-HHmmss}.dump";
            var file = Path.Combine(folder, name);
            CreatePrivateFile(file);
            var psi = new ProcessStartInfo("pg_dump")
            {
                RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false,
            };
            foreach (var arg in new[] { "-Fc", "-f", file, "-h", csb.Host ?? "localhost", "-p", csb.Port.ToString(),
                         "-U", csb.Username ?? "postgres", "-d", csb.Database ?? "postgres" })
                psi.ArgumentList.Add(arg);
            // Passwort nur über die Umgebung, nie auf der Kommandozeile (wäre in der Prozessliste sichtbar)
            if (!string.IsNullOrEmpty(csb.Password)) psi.Environment["PGPASSWORD"] = csb.Password;
            psi.Environment["PGSSLMODE"] = csb.SslMode switch
            {
                SslMode.Disable => "disable", SslMode.Require => "require", SslMode.VerifyCA => "verify-ca",
                SslMode.VerifyFull => "verify-full", _ => "prefer",
            };

            using var process = Process.Start(psi) ?? throw new InvalidOperationException(L.T("admin.addons.backup.pgDumpNotStarting"));
            var stderr = process.StandardError.ReadToEndAsync(ct);
            _ = process.StandardOutput.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(20));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw new TimeoutException(L.T("admin.addons.backup.pgDumpTimeout")); }

            if (process.ExitCode != 0)
            {
                if (File.Exists(file)) File.Delete(file);
                var message = (await stderr).Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? $"Exit {process.ExitCode}";
                return new AddonBackupInfo(at, null, message.Length > 300 ? message[..300] : message);
            }

            foreach (var old in new DirectoryInfo(folder).GetFiles($"{prefix}*.dump")
                         .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Math.Max(1, keep)))
                old.Delete();
            logger.LogInformation("Datenbank vor dem Addon-Update gesichert: {File}", file);
            return new AddonBackupInfo(at, name, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // pg_dump fehlt (z. B. lokal unter Windows) oder Datenbank nicht erreichbar
            return new AddonBackupInfo(at, null, ex.Message);
        }
    }

    public static string SafeName(string? database)
    {
        var cleaned = new string((database ?? "db").Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
        return cleaned.Length == 0 ? "db" : cleaned.Length > 40 ? cleaned[..40] : cleaned;
    }

    internal static void CreatePrivateDirectory(string folder)
    {
        if (OperatingSystem.IsWindows()) { Directory.CreateDirectory(folder); return; }
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(folder, ownerOnly);
        // Ordner aus älteren Versionen (0755) nachziehen, ebenso dort liegende Sicherungen
        File.SetUnixFileMode(folder, ownerOnly);
        foreach (var existing in Directory.GetFiles(folder, "vor-addon-update-*.dump"))
            File.SetUnixFileMode(existing, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    // Leer und mit 0600 anlegen, bevor pg_dump hineinschreibt: pg_dump übernimmt die Rechte einer vorhandenen Datei
    internal static void CreatePrivateFile(string file)
    {
        if (OperatingSystem.IsWindows()) return;
        using var _ = new FileStream(file, new FileStreamOptions
        {
            Mode = FileMode.Create, Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        });
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

/// <summary>Beim Start vor PluginLoader: Datenbank sichern, wartende Pakete einsetzen, Ergebnis für die Anzeige festhalten.</summary>
public static class AddonStartup
{
    public static async Task<IReadOnlyList<AppliedAddon>> ApplyStagedAsync(AddonUpdateOptions options, string connectionString,
        AddonPackageVerifier verifier, ILogger logger, Func<Task<AddonBackupInfo>>? backup = null)
    {
        var store = new AddonUpdateStore(options.PluginsPath);
        var staging = Path.Combine(options.PluginsPath, AddonPackages.StagingFolder);
        var installer = new AddonPackageInstaller(options.PluginsPath, AddonUpdateOptions.Host, verifier);
        var rollBacks = installer.ScheduledRollBacks();
        var hasStaging = Directory.Exists(staging) && Directory.EnumerateDirectories(staging).Any();
        if (!hasStaging && rollBacks.Count == 0) return [];
        var waiting = installer.Staged();

        if (options.BackupBeforeApply && (waiting.Count > 0 || rollBacks.Count > 0))
        {
            var info = backup != null
                ? await backup()
                : await AddonDatabaseBackup.RunAsync(connectionString, options.BackupPath, options.KeepBackups, logger);
            store.Update(s => s.LastBackup = info);
            if (info.Error != null)
            {
                // Ohne Sicherung kein Update: Pakete warten weiter, die Anzeige nennt den Grund
                logger.LogError("Addon-Update ausgesetzt, Datenbank-Sicherung fehlgeschlagen: {Error}", info.Error);
                store.Update(s => s.ApplyErrors = waiting.Keys.Concat(rollBacks).Distinct().ToDictionary(k => k, _ => "backupFailed"));
                return [];
            }
        }

        var errors = new Dictionary<string, string>();
        var failed = new List<string>();
        var applied = installer.ApplyStaged((name, ex) =>
        {
            errors[name] = ex is AddonPackageException p ? p.Code : ex.GetType().Name;
            failed.Add(name);
            logger.LogError(ex, "Wartendes Addon-Paket {Name} konnte nicht eingesetzt werden.", name);
        });
        // Fehlerhafte Pakete nicht liegen lassen: sonst stünde jede Nacht wieder ein Neustart an
        foreach (var dir in failed.Select(n => Path.Combine(staging, n)).Where(Directory.Exists))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var a in applied)
            logger.LogWarning("Addon {Key} eingesetzt: {Previous} → {Version}", a.Key, a.PreviousVersion ?? "neu", a.Version);

        store.Update(s =>
        {
            s.LastApplyUtc = DateTime.UtcNow;
            s.LastApplied = applied.Select(a => new AddonAppliedEntry(a.Key, a.Version, a.PreviousVersion)).ToList();
            s.ApplyErrors = errors;
        });
        return applied;
    }
}

/// <summary>Holt Pakete vom Lizenzserver (nur bei gültiger Lizenz und nur freigeschaltete Addons) und legt sie als wartend ab.</summary>
public sealed class AddonUpdateService(
    AddonUpdateOptions options, AddonPackageVerifier verifier, ILicenseStatus license, IConfiguration config,
    IHttpClientFactory httpFactory, ILogger<AddonUpdateService> logger, AddonBootState? boot = null)
{
    public const string HttpClientName = "addon-packages";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AddonUpdateStore Store { get; } = new(options.PluginsPath);
    public AddonPackageInstaller Installer => new(options.PluginsPath, AddonUpdateOptions.Host, verifier);
    public bool Enabled => verifier.HasTrustedKeys;
    /// <summary>Neustart nötig: ein Paket wartet, eine vorige Version soll zurück, oder die Freischaltung eines installierten
    /// Addons hat sich seit dem Start geändert (siehe <see cref="AddonActivation"/>). Gilt für Knopf, Nacht und Anzeige.</summary>
    public bool RestartPending
    {
        get
        {
            var i = Installer;
            return i.Staged().Count > 0 || i.ScheduledRollBacks().Count > 0 || ActivationChanges().Any;
        }
    }

    /// <summary>Was ein Neustart einsetzen würde, als Text zum Vergleichen (wartende Pakete mit Version, Rückkehr zur vorigen
    /// Version, geänderte Freischaltung); null, wenn nichts wartet.</summary>
    public string? PendingSignature()
    {
        var i = Installer;
        var changes = ActivationChanges();
        var parts = i.Staged().Select(p => $"{p.Key}={p.Value}")
            .Concat(i.ScheduledRollBacks().Select(k => $"rollback:{k}"))
            .Concat(changes.Activate.Select(k => $"on:{k}"))
            .Concat(changes.Deactivate.Select(k => $"off:{k}"))
            .Select(s => s.ToLowerInvariant()).Order(StringComparer.Ordinal).ToList();
        return parts.Count == 0 ? null : string.Join(';', parts);
    }

    /// <summary>Was ein Neustart an der Freischaltung installierter Addons ändern würde. Solange der Lizenzstand unbekannt ist
    /// (Schlüssel eingetragen, aber noch keine Antwort vom Lizenzserver), nichts.</summary>
    public AddonActivationChanges ActivationChanges()
    {
        if (boot == null) return AddonActivationChanges.None;
        IReadOnlySet<string>? now;
        if (LicenseKeySettings.Clean(config["Licensing:Key"]) == null) now = null; // ohne Schlüssel lädt ein Start alles
        else if (license.LastSuccessfulCheckUtc == null) return AddonActivationChanges.None;
        else now = license.EntitledAddonKeys;
        try { return AddonActivation.Compare(Installer.Installed(), boot, now, options.RequireSignature); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return AddonActivationChanges.None; }
    }

    /// <summary>Beim Lizenzserver nachsehen und Fehlendes/Neueres ablegen. Gibt die Zahl neu abgelegter Pakete zurück.</summary>
    public async Task<int> CheckAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var outcome = await RunAsync(ct);
            if (outcome.Error != null)
                Store.Update(s => { s.LastCheckUtc = DateTime.UtcNow; s.LastCheckError = outcome.Error; });
            return outcome.Staged;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Addon-Pakete: Plugin-Ordner nicht beschreibbar.");
            TryRecordError("pluginsReadOnly");
            return 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(int Staged, string? Error)> RunAsync(CancellationToken ct)
    {
        if (!verifier.HasTrustedKeys) return (0, "noTrustedKeys");
        var key = LicenseKeySettings.Clean(config["Licensing:Key"]);
        var domain = config["Licensing:Domain"];
        // Ohne Schlüssel oder mit abgelehnter Lizenz wird nichts geholt, und schon Wartendes verfällt (sonst käme es beim
        // nächsten Start trotzdem).
        if (key == null || string.IsNullOrEmpty(domain)) { DiscardAllWaiting("noKey"); return (0, "noKey"); }
        if (license.State == LicenseState.NotLicensed) { DiscardAllWaiting("notLicensed"); return (0, "notLicensed"); }
        if (!Store.Writable()) return (0, "pluginsReadOnly");
        if (Store.ForeignInstance(domain) is { } other)
        {
            logger.LogWarning("Plugin-Ordner gehört laut {File} zu {Other} — Addon-Pakete werden nicht geholt.", AddonUpdateStore.InstanceFileName, other);
            return (0, "foreignInstance");
        }

        var held = Store.Read().Held.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var auto = new AddonAutoInstaller(httpFactory.CreateClient(HttpClientName), LicenseTrust.BaseUrls(config), Installer);
        var result = await auto.RunAsync(key, domain, AddonUpdateOptions.Host, license.EntitledAddonKeys, ct, held);
        // AutoInstallResult.Nothing kommt nur, wenn kein Lizenzserver erreichbar war
        if (ReferenceEquals(result, AutoInstallResult.Nothing)) return (0, "serverUnreachable");

        foreach (var m in result.Staged) logger.LogInformation("Addon-Paket {Key} {Version} abgelegt, wird beim nächsten Start eingesetzt.", m.Key, m.Version);
        foreach (var (k, e) in result.Errors) logger.LogWarning("Addon-Paket {Key} nicht abgelegt: {Error}", k, e);
        foreach (var (k, v) in result.Discarded)
            logger.LogWarning("Wartendes Addon-Paket {Key} {Version} verworfen: wird nicht mehr angeboten (zurückgezogen oder nicht freigeschaltet).", k, v);
        Store.Update(s =>
        {
            s.LastCheckUtc = DateTime.UtcNow;
            s.LastCheckError = null;
            s.Available = result.Available.ToList();
            s.DownloadErrors = new Dictionary<string, string>(result.Errors);
        });
        return (result.Staged.Count, null);
    }

    private void DiscardAllWaiting(string reason)
    {
        try
        {
            if (!Store.Writable()) return;
            foreach (var (k, v) in Installer.Staged())
                if (Installer.DiscardStaged(k))
                    logger.LogWarning("Wartendes Addon-Paket {Key} {Version} verworfen ({Reason}).", k, v, reason);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Wartende Addon-Pakete ließen sich nicht verwerfen."); }
    }

    private void TryRecordError(string code)
    {
        try { Store.Update(s => { s.LastCheckUtc = DateTime.UtcNow; s.LastCheckError = code; }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Beendet die API, Docker startet sie per restart: unless-stopped neu (siehe SystemController).</summary>
public sealed class SystemRestarter(IHostApplicationLifetime lifetime, ILogger<SystemRestarter> logger)
{
    private static readonly TimeSpan StopDelay = TimeSpan.FromSeconds(1);
    private int _scheduled;

    /// <summary>Die Antwort an den Browser geht vor dem Beenden raus.</summary>
    public void Schedule(string reason)
    {
        if (Interlocked.Exchange(ref _scheduled, 1) == 1) return;
        logger.LogWarning("Neustart: {Reason}", reason);
        _ = Task.Run(async () =>
        {
            await Task.Delay(StopDelay);
            lifetime.StopApplication();
        });
    }
}

/// <summary>Sieht regelmäßig nach neuen Paketen und startet nachts neu, wenn eines wartet oder sich die Freischaltung eines
/// installierten Addons geändert hat (abschaltbar mit Addons:AutoUpdate=false). Mit Addons:ApplyImmediately gleich.</summary>
public sealed class AddonUpdateWorker(AddonUpdateService updates, AddonUpdateOptions options, SystemRestarter restarter,
    ILogger<AddonUpdateWorker> logger) : BackgroundService
{
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(2);
    /// <summary>Kein nächtlicher Neustart kurz nach einem Start (sonst nach dem Neustart gleich noch einer im selben Fenster).</summary>
    private static readonly TimeSpan MinUptime = TimeSpan.FromMinutes(30);
    /// <summary>Sofort-Neustart frühestens so lange nach dem Start: Nach dem Start erst einmal nachsehen, und nie im Minutentakt.</summary>
    public static readonly TimeSpan ImmediateMinUptime = TimeSpan.FromMinutes(3);
    private readonly DateTime _startedUtc = DateTime.UtcNow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.AutoUpdate || !updates.Enabled) return;
        try { await Task.Delay(FirstCheckDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        var nextCheck = DateTime.UtcNow;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            var now = DateTime.UtcNow;
            try
            {
                if (now >= nextCheck)
                {
                    nextCheck = now + options.CheckInterval;
                    await updates.CheckAsync(stoppingToken);
                }
                if (Decide(options, now - _startedUtc, options.LocalNow(now), () => updates.RestartPending,
                        updates.PendingSignature, () => updates.Store.Read().LastImmediateRestart) is { } d)
                {
                    if (d.Signature != null) updates.Store.Update(s => s.LastImmediateRestart = d.Signature);
                    restarter.Schedule(d.Reason);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Addon-Pakete: Lauf fehlgeschlagen.");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    public sealed record RestartDecision(string Reason, string? Signature);

    /// <summary>
    /// Jetzt neu starten? Nachts im Fenster, wenn etwas wartet. Mit Addons:ApplyImmediately auch gleich, aber nur für etwas, wofür
    /// noch nicht sofort neu gestartet wurde (<paramref name="lastImmediate"/>): Scheitert ein Paket beim Einsetzen und kommt mit
    /// der nächsten Abfrage wieder, bleibt es bei der Nacht. Signature ist gesetzt, wenn der Sofort-Neustart greift. Null = nicht.
    /// </summary>
    public static RestartDecision? Decide(AddonUpdateOptions options, TimeSpan uptime, DateTime localNow, Func<bool> pending,
        Func<string?> signature, Func<string?> lastImmediate)
    {
        if (uptime >= MinUptime && options.InRestartWindow(localNow) && pending())
            return new("Addon-Update oder geänderte Freischaltung wartet, nächtlicher Neustart", null);
        if (!options.ApplyImmediately || uptime < ImmediateMinUptime) return null;
        var sig = signature();
        if (sig == null || sig == lastImmediate()) return null;
        return new("Addon-Update oder geänderte Freischaltung wartet, Neustart sofort (Addons:ApplyImmediately)", sig);
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
