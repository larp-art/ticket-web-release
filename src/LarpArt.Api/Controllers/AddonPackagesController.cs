using LarpArt.Api.Plugins;
using LarpArt.PluginContracts.Licensing;
using LarpArt.PluginContracts.Packages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Einstellungen → Addons, Abschnitt "Installation und Updates": was installiert ist, was der Lizenzserver anbietet, was auf den
/// Neustart wartet, Fehler und letzte Sicherung. Knöpfe: jetzt nachsehen, jetzt installieren/aktivieren und neu starten, vorige Version
/// zurückholen (hält das Addon danach an), Updates wieder zulassen, Plugin-Ordner für diese Instanz übernehmen.
/// </summary>
[ApiController]
[Route("api/admin/addon-packages")]
[Authorize(Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AddonPackagesController(
    AddonUpdateService updates, AddonUpdateOptions options, IReadOnlyList<LoadedPlugin> loaded, ILicenseStatus license,
    LicenseGuard guard, IConfiguration config, SystemRestarter restarter, ILogger<AddonPackagesController> logger) : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(Overview());

    /// <summary>Lizenz neu prüfen, beim Lizenzserver nachsehen und Fehlendes/Neueres herunterladen (eingesetzt wird beim Neustart).
    /// Die Lizenz zuerst, damit ein gerade freigeschaltetes Addon gleich angeboten und als freigeschaltet angezeigt wird.</summary>
    [HttpPost("check")]
    public async Task<IActionResult> Check(CancellationToken ct)
    {
        await guard.CheckNowAsync(ct);
        await updates.CheckAsync(ct);
        return Ok(Overview());
    }

    /// <summary>
    /// Lizenz prüfen, nachsehen, herunterladen und neu starten, wenn danach ein Neustart nötig ist (dieselbe Regel wie nachts:
    /// <see cref="AddonUpdateService.RestartPending"/>, also auch, wenn ein installiertes Addon seit dem Start freigeschaltet
    /// oder aus der Lizenz genommen wurde). Geladen wird nur beim Start.
    /// </summary>
    [HttpPost("install")]
    public async Task<IActionResult> Install(CancellationToken ct)
    {
        await guard.CheckNowAsync(ct);
        await updates.CheckAsync(ct);
        var restarting = updates.RestartPending;
        if (restarting)
        {
            var changes = updates.ActivationChanges();
            restarter.Schedule($"Addon-Installation/-Aktivierung im Admin-Bereich ausgelöst von {User.Identity?.Name}"
                + (changes.Activate.Count > 0 ? $", aktivieren: {string.Join(", ", changes.Activate)}" : "")
                + (changes.Deactivate.Count > 0 ? $", abschalten: {string.Join(", ", changes.Deactivate)}" : ""));
        }
        return Ok(new { restarting, overview = Overview() });
    }

    private bool IsLoaded(string key) => loaded.Any(p => string.Equals(p.Module.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Vorige Version beim nächsten Start zurückholen. Das Addon wird danach nicht mehr automatisch aktualisiert, bis es
    /// freigegeben wird.</summary>
    [HttpPost("{key}/rollback")]
    public IActionResult RollBack(string key)
    {
        if (!AddonPackages.IsValidKey(key) || !updates.Installer.ScheduleRollBack(key)) return NotFound(new { error = "noPreviousVersion" });
        updates.Store.Update(s =>
        {
            if (!s.Held.Contains(key, StringComparer.OrdinalIgnoreCase)) s.Held.Add(key);
        });
        logger.LogWarning("Addon {Key}: Zurückholen der vorigen Version vorgemerkt von {User}, wirkt nach dem Neustart.", key, User.Identity?.Name);
        return Ok(Overview());
    }

    /// <summary>Vorgemerktes Zurückholen abbrechen (das Addon bleibt zurückgehalten, bis es freigegeben wird).</summary>
    [HttpDelete("{key}/rollback")]
    public IActionResult CancelRollBack(string key)
    {
        updates.Installer.CancelRollBack(key);
        return Ok(Overview());
    }

    /// <summary>Zurückgehaltenes Addon wieder automatisch aktualisieren.</summary>
    [HttpDelete("{key}/hold")]
    public IActionResult Release(string key)
    {
        updates.Store.Update(s => s.Held.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)));
        return Ok(Overview());
    }

    /// <summary>Plugin-Ordner für diese Instanz übernehmen (er war einer anderen Domain zugeordnet, z. B. nach einem Domainwechsel).</summary>
    [HttpPost("claim")]
    public IActionResult Claim()
    {
        if (config["Licensing:Domain"] is not { Length: > 0 } domain) return BadRequest(new { error = "noDomain" });
        updates.Store.ClaimInstance(domain);
        logger.LogWarning("Plugin-Ordner für {Domain} übernommen von {User}.", domain, User.Identity?.Name);
        return Ok(Overview());
    }

    private object Overview()
    {
        var installer = updates.Installer;
        var status = updates.Store.Read();
        var installed = installer.Installed();
        var staged = installer.Staged();
        var rollBacks = installer.ScheduledRollBacks().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previous = PreviousVersions();
        var held = status.Held.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var domain = config["Licensing:Domain"] ?? "";
        var installedByKey = installed.ToDictionary(a => a.Key, StringComparer.OrdinalIgnoreCase);
        var changes = updates.ActivationChanges();

        return new
        {
            enabled = updates.Enabled,
            autoUpdate = options.AutoUpdate,
            restartTime = options.RestartTime.ToString("HH:mm"),
            applyImmediately = options.ApplyImmediately,
            checkMinutes = (int)options.CheckInterval.TotalMinutes,
            timeZone = options.TimeZone,
            backupBeforeApply = options.BackupBeforeApply,
            requireSignature = options.RequireSignature,
            pluginsWritable = updates.Store.Writable(),
            foreignInstance = ForeignInstanceReadOnly(domain),
            restartPending = updates.RestartPending,
            installed = installed.Select(a => new
            {
                key = a.Key,
                version = a.Version,
                fromPackage = a.FromPackage,
                loaded = IsLoaded(a.Key),
                entitled = license.IsAddonEntitled(a.Key),
                // Freischaltung seit dem Start geändert: wird beim nächsten Neustart geladen bzw. nicht mehr geladen
                activateOnRestart = changes.Activate.Contains(a.Key, StringComparer.OrdinalIgnoreCase),
                deactivateOnRestart = changes.Deactivate.Contains(a.Key, StringComparer.OrdinalIgnoreCase),
                staged = staged.GetValueOrDefault(a.Key),
                previousVersion = previous.GetValueOrDefault(a.Key),
                rollbackScheduled = rollBacks.Contains(a.Key),
                held = held.Contains(a.Key),
            }),
            // Angebot des Lizenzserver beim letzten Nachsehen, das noch nicht installiert ist
            available = status.Available
                .Where(o => !installedByKey.ContainsKey(o.Key))
                .Select(o => new { key = o.Key, version = o.Version, size = o.Size, staged = staged.GetValueOrDefault(o.Key) }),
            updates = status.Available
                .Where(o => installedByKey.TryGetValue(o.Key, out var have) && (have.Version == null
                    || AddonPackages.CompareVersions(have.Version, o.Version) < 0))
                .Select(o => new { key = o.Key, version = o.Version, installedVersion = installedByKey[o.Key].Version, held = held.Contains(o.Key) }),
            // Freigeschaltet, aber weder installiert noch beim letzten erfolgreichen Nachsehen angeboten: für dieses Addon liegt
            // (noch) kein Paket auf dem Lizenzserver, es lässt sich nur von Hand installieren. Probephase (*) nennt keine Namen.
            withoutPackage = status.LastCheckUtc != null && status.LastCheckError == null
                ? license.EntitledAddonKeys
                    .Where(k => k != LicenseEntitlements.All && !installedByKey.ContainsKey(k)
                        && !status.Available.Any(o => string.Equals(o.Key, k, StringComparison.OrdinalIgnoreCase)))
                    .Order(StringComparer.OrdinalIgnoreCase).ToList()
                : [],
            lastCheck = status.LastCheckUtc,
            lastCheckError = status.LastCheckError,
            downloadErrors = status.DownloadErrors,
            lastApply = status.LastApplyUtc,
            lastApplied = status.LastApplied,
            applyErrors = status.ApplyErrors,
            lastBackup = status.LastBackup,
        };
    }

    // Nur lesen: Die Anzeige soll den Ordner nicht beanspruchen (das macht erst das Nachsehen)
    private string? ForeignInstanceReadOnly(string domain)
    {
        var path = Path.Combine(options.PluginsPath, AddonUpdateStore.InstanceFileName);
        try
        {
            if (!System.IO.File.Exists(path)) return null;
            var owner = System.IO.File.ReadAllText(path).Trim();
            return owner.Length == 0 || string.Equals(owner, domain, StringComparison.OrdinalIgnoreCase) ? null : owner;
        }
        catch (IOException) { return null; }
    }

    private Dictionary<string, string?> PreviousVersions()
    {
        var root = Path.Combine(options.PluginsPath, AddonPackages.PreviousFolder);
        if (!Directory.Exists(root)) return new(StringComparer.OrdinalIgnoreCase);
        return new AddonPackageInstaller(root, AddonUpdateOptions.Host, AddonPackageVerifier.Default).Installed()
            .ToDictionary(a => a.Key, a => a.Version, StringComparer.OrdinalIgnoreCase);
    }
}
