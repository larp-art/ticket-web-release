using LarpArt.Application;
using LarpArt.Api.Authorization;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using LarpArt.Localization;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/settings")]
public class SettingsController(
    AppDbContext db,
    IEmailConfigService emailConfig,
    IFeatureFlagService featureFlags,
    IConfiguration config,
    IWebHostEnvironment env,
    IDataProtectionProvider dataProtection) : ControllerBase
{
    // Favicon-Upload: bewusst OHNE .svg (SVG-Upload = Stored-XSS-Risiko, siehe Security-Audit).
    static readonly HashSet<string> FaviconExtensions =
        [".ico", ".png", ".gif", ".webp", ".jpg", ".jpeg"];

    string UploadsDir => config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads");

    [HttpGet("site")]
    public async Task<IActionResult> GetSiteUrl(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        // Tatsächlich verwendeter Wert (inkl. Fallback auf SITE_URL), nicht die rohe Vorbelegung.
        return Ok(new { siteUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]) });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("site")]
    public async Task<IActionResult> UpdateSiteUrl([FromBody] SiteUrlRequest request, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        var siteUrl = request.SiteUrl?.Trim().TrimEnd('/');
        settings.SiteUrl = string.IsNullOrEmpty(siteUrl) ? SiteSettings.DefaultSiteUrl : siteUrl;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Bewusst ohne [Authorize]: Navbar/App.tsx fragen das für jeden Besucher ab (Banner bzw.
    // Wartungsseite), das Anmeldeformular und der Registrierungs-Endpunkt selbst ebenso — siehe
    // RegistrationsController.Register. Die drei Stufen selbst sind nicht sensibel.
    [HttpGet("maintenance")]
    public async Task<IActionResult> GetMaintenanceMode(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(new { mode = settings?.MaintenanceMode ?? "off" });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("maintenance")]
    public async Task<IActionResult> UpdateMaintenanceMode([FromBody] MaintenanceModeRequest request, CancellationToken ct)
    {
        if (request.Mode is not ("off" or "medium" or "on"))
            return BadRequest(L.T("admin.settings.maintenanceModeInvalid"));

        var settings = await GetOrCreateSettings(ct);
        settings.MaintenanceMode = request.Mode;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("social")]
    public async Task<IActionResult> GetSocialLinks(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings?.SocialLinksJson == null) return Ok(Array.Empty<object>());
        return Content(settings.SocialLinksJson, "application/json");
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("social")]
    public async Task<IActionResult> UpdateSocialLinks([FromBody] JsonElement body, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        settings.SocialLinksJson = body.GetRawText();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("analytics")]
    public async Task<IActionResult> GetAnalytics(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(new { googleAnalyticsId = settings?.GoogleAnalyticsId });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("analytics")]
    public async Task<IActionResult> UpdateAnalytics([FromBody] AnalyticsRequest request, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        settings.GoogleAnalyticsId = string.IsNullOrWhiteSpace(request.GoogleAnalyticsId)
            ? null : request.GoogleAnalyticsId.Trim();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("email-config")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetEmailConfig(CancellationToken ct)
    {
        var rules = await emailConfig.GetAllRulesAsync(ct);
        return Ok(rules.ToDictionary(
            kvp => kvp.Key,
            kvp => new { enabled = kvp.Value.Enabled, sendImmediately = kvp.Value.SendImmediately }));
    }

    [HttpPut("email-config")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateEmailConfig([FromBody] Dictionary<string, EmailRuleRequest> rules, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        settings.EmailConfigJson = System.Text.Json.JsonSerializer.Serialize(rules);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("branding")]
    public async Task<IActionResult> GetBranding(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(new { siteName = settings?.SiteName, navbarLogoUrl = settings?.NavbarLogoUrl, footerLogoUrl = settings?.FooterLogoUrl, faviconUrl = settings?.FaviconUrl });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("branding")]
    public async Task<IActionResult> UpdateBranding([FromBody] BrandingRequest request, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        settings.SiteName = string.IsNullOrWhiteSpace(request.SiteName) ? null : request.SiteName.Trim();
        settings.NavbarLogoUrl = string.IsNullOrWhiteSpace(request.NavbarLogoUrl) ? null : request.NavbarLogoUrl.Trim();
        settings.FooterLogoUrl = string.IsNullOrWhiteSpace(request.FooterLogoUrl) ? null : request.FooterLogoUrl.Trim();
        settings.FaviconUrl = string.IsNullOrWhiteSpace(request.FaviconUrl) ? null : request.FaviconUrl.Trim();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Nimmt eine Favicon-Datei entgegen, legt sie unter /uploads/ ab und gibt die URL zurück.
    // Die Zuordnung wird erst durch das anschließende PUT /settings/branding gespeichert
    // (gleiche Semantik wie bei den Logo-Feldern).
    [Authorize(Roles = "Admin")]
    [HttpPost("favicon")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> UploadFavicon(IFormFile file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
            return BadRequest(L.T("admin.settings.noFile"));

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!FaviconExtensions.Contains(ext))
            return BadRequest(L.T("admin.settings.fileTypeNotAllowedList", ("extension", ext), ("allowed", string.Join(", ", FaviconExtensions))));

        Directory.CreateDirectory(UploadsDir);
        var fileName = $"favicon-{Guid.NewGuid():N}{ext}";
        var path = Path.Combine(UploadsDir, fileName);
        await using (var fs = System.IO.File.Create(path))
            await file.CopyToAsync(fs, ct);

        return Ok(new { faviconUrl = $"/uploads/{fileName}" });
    }

    [HttpGet("payment-request-template")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetPaymentRequestTemplate(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings?.PaymentRequestTemplateJson == null) return Ok(null);
        return Content(settings.PaymentRequestTemplateJson, "application/json");
    }

    [HttpPut("payment-request-template")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdatePaymentRequestTemplate([FromBody] JsonElement body, CancellationToken ct)
    {
        // Verwendungszweck nur im SEPA-Zeichensatz; was die Platzhalter einsetzen, bereinigt der Versand (Sepa.Clean)
        if (body.ValueKind == JsonValueKind.Object
            && body.EnumerateObject().FirstOrDefault(p => p.Name.Equals("verwendungszweck", StringComparison.OrdinalIgnoreCase)) is { Value.ValueKind: JsonValueKind.String } purpose
            && LarpArt.Application.Sepa.InvalidChars(purpose.Value.GetString(), ignorePlaceholders: true) is { Count: > 0 } chars)
            return BadRequest(new { error = L.T("admin.sepa.purposeInvalid", ("chars", string.Join(" ", chars))) });
        var settings = await GetOrCreateSettings(ct);
        settings.PaymentRequestTemplateJson = body.GetRawText();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Öffentliche Veranstaltungsliste (Konfiguration → Events): vergangene Veranstaltungen zeigen oder nicht
    /// <summary>Charakter-Bewerbungen: erlaubte Bilder je Bewerbung (0 = keine, nach oben offen).</summary>
    [HttpGet("applications")]
    [Authorize(Policy = "EditEvents")]
    public async Task<IActionResult> GetApplications(CancellationToken ct) =>
        Ok(new { MaxImages = await db.SiteSettings.Select(s => (int?)s.MaxApplicationImages).FirstOrDefaultAsync(ct) ?? SiteSettings.DefaultMaxApplicationImages });

    [HttpPut("applications")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateApplications([FromBody] ApplicationSettingsRequest request, CancellationToken ct)
    {
        if (request.MaxImages is not { } max || max < 0)
            return BadRequest(new { error = L.T("admin.settings.wholeNumberRequired") });
        var settings = await GetOrCreateSettings(ct);
        settings.MaxApplicationImages = max;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("event-list")]
    [Authorize(Policy = "EditEvents")]
    public async Task<IActionResult> GetEventListSettings(CancellationToken ct)
    {
        var s = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(new EventListSettingsDto(s?.ShowPastEvents ?? true));
    }

    [HttpPut("event-list")]
    [Authorize(Policy = "EditEvents")]
    public async Task<IActionResult> UpdateEventListSettings([FromBody] EventListSettingsDto request, CancellationToken ct)
    {
        var s = await GetOrCreateSettings(ct);
        s.ShowPastEvents = request.ShowPastEvents;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Einbinden per <iframe> (Konfiguration → Webseite): fremde Seiten, die diese Instanz einbetten dürfen, siehe EmbedOrigins
    [HttpGet("embed")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetEmbedSettings(CancellationToken ct)
    {
        var s = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        return Ok(new { origins = EmbedOrigins.Parse(s?.EmbedFrameAncestors) });
    }

    [HttpPut("embed")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateEmbedSettings([FromBody] EmbedSettingsRequest request, CancellationToken ct)
    {
        var origins = new List<string>();
        foreach (var entry in (request.Origins ?? []).Where(o => !string.IsNullOrWhiteSpace(o)))
        {
            if (EmbedOrigins.Normalize(entry) is not { } origin)
                return BadRequest(new
                {
                    code = "invalidOrigin", entry = entry.Trim(),
                    error = L.T("admin.settings.embedOriginInvalid", ("entry", entry.Trim())),
                });
            if (!origins.Contains(origin)) origins.Add(origin);
        }
        if (origins.Count > EmbedOrigins.MaxEntries)
            return BadRequest(new { code = "tooMany", error = L.T("admin.settings.embedTooMany", ("max", EmbedOrigins.MaxEntries)) });

        var s = await GetOrCreateSettings(ct);
        s.EmbedFrameAncestors = origins.Count == 0 ? null : string.Join(' ', origins);
        await db.SaveChangesAsync(ct);
        return Ok(new { origins });
    }

    // Für den internen nginx (nginx.conf.template, Unteranfrage je Seitenaufruf, dort kurz zwischengespeichert): die erlaubten
    // Einbetter als Header, den nginx in die CSP-Angabe frame-ancestors setzt. Bewusst ohne [Authorize]: Die Liste steht
    // ohnehin in jedem Antwort-Header der Seite. Ohne Inhalt, damit nichts zwischengespeichert werden muss als der Header.
    [HttpGet("/api/embed/frame-ancestors")]
    public async Task<IActionResult> GetFrameAncestors(CancellationToken ct)
    {
        var stored = await db.SiteSettings.AsNoTracking().Select(s => s.EmbedFrameAncestors).FirstOrDefaultAsync(ct);
        var origins = EmbedOrigins.Parse(stored);
        if (origins.Count > 0) Response.Headers["X-Frame-Ancestors"] = string.Join(' ', origins);
        return NoContent();
    }

    // Vorlage für neue Veranstaltungen (Konfiguration → Events): welche abschaltbaren Bereiche an sind, siehe EventModules
    [HttpGet("event-modules")]
    [Authorize(Policy = "EditEvents")]
    public async Task<IActionResult> GetEventModuleDefaults(CancellationToken ct) =>
        Ok(EventModuleDefaults.Template(await db.SiteSettings.FirstOrDefaultAsync(ct)));

    [HttpPut("event-modules")]
    [Authorize(Policy = "EditEvents")]
    public async Task<IActionResult> UpdateEventModuleDefaults([FromBody] Dictionary<string, bool> request, CancellationToken ct)
    {
        var s = await GetOrCreateSettings(ct);
        s.EventModuleDefaultsJson = EventModuleDefaults.SerializeTemplate(request);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Storno-Staffel der Instanz (Zahlungsdaten-Formular), siehe CancellationPolicy. Policy null = keine Staffel.
    // Auch für den Editor freigegebener Veranstaltungen (zeigt dort, was ohne eigene Staffel gilt)
    [HttpGet("cancellation-policy")]
    [EventAccess(EventRights.View, GlobalPolicy = "EditPaymentRecipients", Route = EventRoute.Any)]
    public async Task<IActionResult> GetCancellationPolicy(CancellationToken ct)
    {
        var s = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(new CancellationPolicyDto(CancellationPolicy.Parse(s?.CancellationPolicyJson)));
    }

    [HttpPut("cancellation-policy")]
    [Authorize(Policy = "EditPaymentRecipients")]
    public async Task<IActionResult> UpdateCancellationPolicy([FromBody] CancellationPolicyDto request, CancellationToken ct)
    {
        if (request.Policy?.Validate() is { } error) return BadRequest(new { error });
        var s = await GetOrCreateSettings(ct);
        s.CancellationPolicyJson = request.Policy?.ToJson();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Rechnungen und Quittungen (Einstellungen → Tickets), siehe InvoiceSettings
    [HttpGet("invoice")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetInvoiceSettings(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(InvoiceSettings.Parse(settings?.InvoiceSettingsJson));
    }

    [HttpPut("invoice")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateInvoiceSettings([FromBody] InvoiceSettings request, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        settings.InvoiceSettingsJson = request.Normalize().Serialize();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Kartendienste (Einstellungen → Location), siehe MapSettings. Lesen bewusst ohne [Authorize]: die Veranstaltungsseite fragt
    // für jeden Besucher ab, welche Karte und welche Kartenlinks sie zeigen darf.
    [HttpGet("maps")]
    public async Task<IActionResult> GetMapSettings(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(MapSettings.Parse(settings?.MapSettingsJson));
    }

    [HttpPut("maps")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateMapSettings([FromBody] MapSettings request, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        settings.MapSettingsJson = request.Normalize().Serialize();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // "Addons" im Admin-UI — siehe Kommentar in FeatureFlagService, warum das im Code
    // FeatureFlag statt Addon heißt. Bewusst ohne [Authorize]: Navbar.tsx (öffentliche Seite)
    // fragt das für jeden Besucher ab, um z.B. den Sprachumschalter ein-/auszublenden — mit
    // Admin-Pflicht bekäme jeder abgemeldete Besucher 401 und die Response-Interceptor-Logik
    // in api/client.ts würde ihn in einer Endlosschleife auf /login umleiten (siehe Testserver-
    // Flacker-Bug, 2026-09-06). Die Flag-Zustände selbst sind nicht sensibel.
    [HttpGet("feature-flags")]
    public async Task<IActionResult> GetFeatureFlags(CancellationToken ct)
    {
        var states = await featureFlags.GetAllStatesAsync(ct);
        var result = FeatureFlagService.Registry.Select(f => new
        {
            f.Key,
            f.Name,
            f.Description,
            enabled = states.GetValueOrDefault(f.Key, f.DefaultEnabled),
        });
        return Ok(result);
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("feature-flags")]
    public async Task<IActionResult> UpdateFeatureFlags([FromBody] Dictionary<string, bool> states, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        var overrides = FeatureFlagService.Registry
            .Where(f => states.TryGetValue(f.Key, out var enabled) && enabled != f.DefaultEnabled)
            .ToDictionary(f => f.Key, f => states[f.Key]);
        settings.DisabledFeatureFlagsJson = JsonSerializer.Serialize(overrides);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Bewusst nur [Authorize] statt Admin-Rolle: jede im Admin-Bereich angemeldete Rolle
    // (Registrar, CheckIn, ...) muss ihre eigenen Auto-Logoff-Schwellenwerte abfragen können,
    // nicht nur Admins. Wird ausschließlich aus dem bereits durch RequireAdmin geschützten
    // Admin-Layout heraus aufgerufen (siehe AutoLogoffGuard.tsx), nie von der öffentlichen Seite.
    [Authorize]
    [HttpGet("auto-logoff")]
    public async Task<IActionResult> GetAutoLogoff(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        return Ok(new
        {
            inactivityMinutes = settings?.AutoLogoffInactivityMinutes ?? 60,
            absoluteMinutes = settings?.AutoLogoffAbsoluteMinutes ?? 480,
            warningSeconds = settings?.AutoLogoffWarningSeconds ?? 60,
        });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("auto-logoff")]
    public async Task<IActionResult> UpdateAutoLogoff([FromBody] AutoLogoffRequest request, CancellationToken ct)
    {
        var settings = await GetOrCreateSettings(ct);
        settings.AutoLogoffInactivityMinutes = Math.Max(0, request.InactivityMinutes);
        settings.AutoLogoffAbsoluteMinutes = Math.Max(0, request.AbsoluteMinutes);
        settings.AutoLogoffWarningSeconds = Math.Max(0, request.WarningSeconds);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Rollen, für die die Zwei-Faktor-Anmeldung Pflicht ist (Einstellungen → Benutzer).</summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("two-factor")]
    public async Task<IActionResult> GetTwoFactor(CancellationToken ct)
    {
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        return Ok(new { requiredRoles = LarpArt.Api.Services.TwoFactorService.ParseRoles(settings?.TwoFactorRequiredRolesJson) });
    }

    /// <summary>Wirkt beim nächsten Login: Konten mit einer dieser Rollen und ohne zweiten Faktor müssen ihn dann einrichten.</summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("two-factor")]
    public async Task<IActionResult> UpdateTwoFactor([FromBody] TwoFactorSettingsRequest request, CancellationToken ct)
    {
        var known = await db.Roles.Select(r => r.Name!).ToListAsync(ct);
        var roles = (request.RequiredRoles ?? []).Where(r => known.Contains(r) || r == LarpArt.Api.Services.TwoFactorService.EventAccessKey).Distinct().OrderBy(r => r).ToList();
        var settings = await GetOrCreateSettings(ct);
        settings.TwoFactorRequiredRolesJson = roles.Count == 0 ? null : JsonSerializer.Serialize(roles);
        await db.SaveChangesAsync(ct);
        return Ok(new { requiredRoles = roles });
    }


    // SMTP-Zugangsdaten — siehe SmtpEmailService für den Lesepfad (fällt auf .env/secrets
    // zurück, falls hier noch nichts gesetzt ist) und SiteSettings für den Hintergrund zur
    // Verschlüsselung. Nicht zu verwechseln mit /settings/email-config oben (IEmailConfigService,
    // steuert WELCHE E-Mail-Typen versendet werden). Das gespeicherte Passwort wird NIE
    // zurückgegeben, nur ob eines gesetzt ist.
    [Authorize(Roles = "Admin")]
    [HttpGet("email-smtp")]
    public async Task<IActionResult> GetEmailSmtp(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        // Fallback-Kette 1:1 wie in SmtpEmailService — sonst zeigt das Formular leere Felder,
        // obwohl der Versand über .env/secrets tatsächlich funktioniert (Werte sind nur noch
        // nie im Admin-UI gespeichert worden). "fromConfig" pro Feld, damit das Frontend
        // anzeigen kann, dass ein Wert (noch) aus der Server-Konfiguration stammt statt aus
        // dem UI gesetzt zu sein.
        var host = settings?.EmailHost ?? config["Email:Host"];
        var port = settings?.EmailPort ?? (int.TryParse(config["Email:Port"], out var p) ? p : null);
        var username = settings?.EmailUsername ?? config["Email:Username"];
        var from = settings?.EmailFrom ?? config["Email:From"];
        var hasPassword = !string.IsNullOrEmpty(settings?.EmailPasswordEncrypted)
            || !string.IsNullOrEmpty(config["Email:Password"]);
        return Ok(new
        {
            host,
            port,
            username,
            from,
            hasPassword,
            fromConfig = new
            {
                host = string.IsNullOrEmpty(settings?.EmailHost) && !string.IsNullOrEmpty(host),
                port = settings?.EmailPort == null && port != null,
                username = string.IsNullOrEmpty(settings?.EmailUsername) && !string.IsNullOrEmpty(username),
                from = string.IsNullOrEmpty(settings?.EmailFrom) && !string.IsNullOrEmpty(from),
                password = string.IsNullOrEmpty(settings?.EmailPasswordEncrypted) && !string.IsNullOrEmpty(config["Email:Password"]),
            },
        });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("email-smtp")]
    public async Task<IActionResult> UpdateEmailSmtp([FromBody] EmailSmtpRequest request, CancellationToken ct)
    {
        if (request.Port is < 1 or > 65535)
            return BadRequest(L.T("admin.settings.portRange"));

        var settings = await GetOrCreateSettings(ct);
        settings.EmailHost = string.IsNullOrWhiteSpace(request.Host) ? null : request.Host.Trim();
        settings.EmailPort = request.Port;
        settings.EmailUsername = string.IsNullOrWhiteSpace(request.Username) ? null : request.Username.Trim();
        settings.EmailFrom = string.IsNullOrWhiteSpace(request.From) ? null : request.From.Trim();
        // Leer/nicht angegeben = bestehendes (verschlüsseltes) Passwort unverändert lassen —
        // das UI schickt es nie im Klartext zurück, ein leeres Feld heißt also "nichts ändern",
        // nicht "Passwort löschen". ClearPassword ist der explizite Weg, es zu entfernen.
        if (request.ClearPassword)
            settings.EmailPasswordEncrypted = null;
        else if (!string.IsNullOrEmpty(request.Password))
            settings.EmailPasswordEncrypted = dataProtection
                .CreateProtector(SiteSettings.EmailPasswordProtectorPurpose)
                .Protect(request.Password);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Verbindungstest für die SMTP-Kachel: prüft Verbindung + Anmeldung (und optional Versand einer Testmail) mit den
    // Formularwerten — leere Felder bzw. leeres Passwort = gespeicherter Wert, so lässt sich ein neues Passwort vor dem
    // Speichern testen. Liefert immer 200 mit success/step/message, damit das UI den Grund anzeigen kann.
    [Authorize(Roles = "Admin")]
    [HttpPost("email-smtp/test")]
    public async Task<IActionResult> TestEmailSmtp([FromBody] EmailSmtpTestRequest request, [FromServices] SmtpEmailService smtp, CancellationToken ct)
    {
        if (request.Port is < 1 or > 65535)
            return BadRequest(L.T("admin.settings.portRange"));
        var result = await smtp.TestAsync(
            new SmtpOverrides(request.Host, request.Port, request.Username, request.Password, request.From),
            request.SendTo, ct);
        return Ok(result);
    }

    async Task<SiteSettings> GetOrCreateSettings(CancellationToken ct)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings != null) return settings;
        settings = new SiteSettings { Id = Guid.NewGuid() };
        db.SiteSettings.Add(settings);
        return settings;
    }
}

public record ApplicationSettingsRequest(int? MaxImages);
public record TwoFactorSettingsRequest(List<string>? RequiredRoles);
public record BrandingRequest(string? SiteName, string? NavbarLogoUrl, string? FooterLogoUrl, string? FaviconUrl);
public record AnalyticsRequest(string? GoogleAnalyticsId);
public record SiteUrlRequest(string? SiteUrl);
public record MaintenanceModeRequest(string Mode);
public record EmailRuleRequest(bool Enabled, bool SendImmediately);
public record CancellationPolicyDto(CancellationPolicy? Policy);
public record EventListSettingsDto(bool ShowPastEvents);
public record EmbedSettingsRequest(List<string>? Origins);
public record AutoLogoffRequest(int InactivityMinutes, int AbsoluteMinutes, int WarningSeconds);
public record EmailSmtpTestRequest(string? Host, int? Port, string? Username, string? Password, string? From, string? SendTo);
public record EmailSmtpRequest(string? Host, int? Port, string? Username, string? Password, string? From, bool ClearPassword = false);
