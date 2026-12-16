using LarpArt.Api.Plugins;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts.Licensing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Lizenzstatus dieser Instanz. Gesperrt wird nie (kein Lesemodus): Ist die Instanz nicht lizenziert, zeigt jede öffentliche
/// Seite einen Hinweis (GET status, ohne Anmeldung), Admins sehen im Dashboard eine Kachel mit Grund und Zeitpunkten
/// (GET details). Prüfung gestört = Token noch gültig, Lizenzserver zuletzt nicht erreichbar: nur die Kachel, kein Hinweis.
/// Den Schlüssel trägt ein Admin unter Einstellungen → Lizenz ein (PUT key, Vorrang vor secrets/Licensing__Key).
/// </summary>
[ApiController]
[Route("api/licensing")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class LicensingController(
    ILicenseStatus status, LicenseGuard guard, IConfiguration config, AppDbContext db, LicenseKeySettings keys,
    ILogger<LicensingController> logger) : ControllerBase
{
    /// <summary>Öffentlich (Hinweisstreifen): nur der Zustand, keine Einzelheiten.</summary>
    [HttpGet("status")]
    public IActionResult GetStatus() => Ok(new { state = StateName(status.State) });

    [HttpGet("details")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetDetails(CancellationToken ct) => Ok(await DetailsAsync(ct));

    /// <summary>Sofort beim Lizenzserver nachfragen (z. B. nachdem ein Ausfall behoben wurde).</summary>
    [HttpPost("check")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CheckNow(CancellationToken ct)
    {
        await guard.CheckNowAsync(ct);
        return Ok(await DetailsAsync(ct));
    }

    public record KeyRequest(string? Key);

    /// <summary>Schlüssel eintragen (leer = eingetragenen Schlüssel entfernen, dann gilt wieder die Secret-Datei) und gleich prüfen.</summary>
    [HttpPut("key")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetKey([FromBody] KeyRequest request, CancellationToken ct)
    {
        var key = LicenseKeySettings.Clean(request.Key);
        if (key != null && (key.Length > LicenseKeySettings.MaxLength || key.Any(char.IsWhiteSpace) || key.Any(char.IsControl)))
            return BadRequest(new { error = "invalidKey" });

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }
        settings.LicenseKey = key;
        await db.SaveChangesAsync(ct);

        config["Licensing:Key"] = keys.Effective(key);
        logger.LogWarning("Lizenzschlüssel im Admin-Bereich {Action} von {User}.", key == null ? "entfernt" : "geändert", User.Identity?.Name);
        await guard.CheckNowAsync(ct);
        return Ok(await DetailsAsync(ct));
    }

    private async Task<object> DetailsAsync(CancellationToken ct)
    {
        var settingsKey = await db.SiteSettings.AsNoTracking().Select(s => s.LicenseKey).FirstOrDefaultAsync(s => s != null, ct);
        var effective = keys.Effective(settingsKey);
        return new
        {
            state = StateName(status.State),
            keyConfigured = status.KeyConfigured,
            keySource = LicenseKeySettings.Source(settingsKey, keys.SecretKey),
            keyHint = LicenseKeySettings.Mask(effective),
            secretKeyPresent = keys.SecretKey != null,
            // Addons und regelmäßige Prüfung richten sich nach dem Schlüssel beim Start
            restartRecommended = effective != keys.KeyAtStart,
            reason = status.Reason,
            validUntil = status.GraceEndsAt,
            lastSuccessfulCheck = status.LastSuccessfulCheckUtc,
            lastFailedCheck = status.LastFailedCheckUtc,
            domain = config["Licensing:Domain"],
            servers = LicenseTrust.BaseUrls(config),
            addons = status.EntitledAddonKeys.Order().ToList(),
        };
    }

    public static string StateName(LicenseState state) => state switch
    {
        LicenseState.Licensed => "licensed",
        LicenseState.CheckFailing => "checkFailing",
        _ => "notLicensed",
    };
}
