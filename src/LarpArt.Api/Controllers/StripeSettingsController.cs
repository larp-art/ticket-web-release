using System.Text.RegularExpressions;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Einstellungen → Online-Zahlung (Stripe): Schalter, geheimer Schlüssel und Webhook-Geheimnis. Beide Geheimnisse liegen
/// verschlüsselt in SiteSettings und werden nie zurückgegeben, nur ob sie gesetzt sind und (beim Schlüssel) Anfang und Ende zum
/// Wiedererkennen. Nach jeder Änderung gilt der neue Stand sofort (<see cref="StripeConfig.ApplyAsync"/>).
/// </summary>
[ApiController]
[Route("api/settings/stripe")]
public partial class StripeSettingsController(
    AppDbContext db,
    IConfiguration config,
    IDataProtectionProvider dataProtection,
    StripeConfig stripe,
    StripeClient client,
    ILogger<StripeSettingsController> logger) : ControllerBase
{
    public const string WebhookPath = "/api/stripe/webhook";
    const int MaxSecretLength = 255;

    // Nur Zeichen, die in Stripe-Schlüsseln vorkommen: nichts, was eine Kopfzeile der Anfrage an Stripe verändern könnte
    [GeneratedRegex(@"\A(sk|rk)_[A-Za-z0-9_]+\z")]
    private static partial Regex SecretKeyPattern();

    [GeneratedRegex(@"\Awhsec_[A-Za-z0-9_+/=\-]+\z")]
    private static partial Regex WebhookSecretPattern();

    [Authorize(Roles = "Admin")]
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) => Ok(await StateAsync(ct));

    /// <summary>Leeres Feld = unverändert (die Oberfläche bekommt die Geheimnisse nie zu sehen); entfernt wird ausdrücklich mit
    /// ClearSecretKey bzw. ClearWebhookSecret.</summary>
    [Authorize(Roles = "Admin")]
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] StripeSettingsRequest request, CancellationToken ct)
    {
        var secretKey = request.SecretKey?.Trim();
        var webhookSecret = request.WebhookSecret?.Trim();
        if (!string.IsNullOrEmpty(secretKey) && KeyError(secretKey) is { } keyError) return BadRequest(new { error = keyError });
        if (!string.IsNullOrEmpty(webhookSecret) && (webhookSecret.Length > MaxSecretLength || !WebhookSecretPattern().IsMatch(webhookSecret)))
            return BadRequest(new { error = L.T("admin.stripe.webhookSecretInvalid") });

        // Erst prüfen, dann ändern: Eine abgelehnte Anfrage lässt nichts Halbes zurück
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        var keyStored = request.ClearSecretKey ? null
            : !string.IsNullOrEmpty(secretKey) ? dataProtection.CreateProtector(SiteSettings.StripeSecretKeyProtectorPurpose).Protect(secretKey)
            : settings?.StripeSecretKeyEncrypted;
        var webhookStored = request.ClearWebhookSecret ? null
            : !string.IsNullOrEmpty(webhookSecret) ? dataProtection.CreateProtector(SiteSettings.StripeWebhookSecretProtectorPurpose).Protect(webhookSecret)
            : settings?.StripeWebhookSecretEncrypted;

        // Einschalten nur mit Schlüssel: dem gespeicherten oder einem aus der Server-Konfiguration
        if (request.Enabled && keyStored == null && !stripe.HasConfiguredSecretKey)
            return BadRequest(new { error = L.T("admin.stripe.keyMissing") });

        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }
        settings.StripeSecretKeyEncrypted = keyStored;
        settings.StripeWebhookSecretEncrypted = webhookStored;
        settings.StripeEnabled = request.Enabled;

        await db.SaveChangesAsync(ct);
        await stripe.ApplyAsync(db, CancellationToken.None);
        var access = stripe.Current;
        logger.LogInformation("Stripe-Einstellungen geändert: eingeschaltet {Enabled}, Schlüssel {KeyHint}, Webhook-Geheimnis {HasWebhookSecret}.",
            access.Enabled, StripeConfig.KeyHint(access.SecretKey) ?? "-", access.WebhookSecret != null);
        return Ok(await StateAsync(ct));
    }

    /// <summary>Verbindungstest: ruft das Stripe-Konto zum eingegebenen Schlüssel ab, ohne Eingabe zum gespeicherten. Antwortet
    /// immer mit 200 und dem Ergebnis, damit die Oberfläche den Grund zeigen kann.</summary>
    [Authorize(Roles = "Admin")]
    [HttpPost("test")]
    public async Task<IActionResult> Test([FromBody] StripeTestRequest? request, CancellationToken ct)
    {
        var entered = request?.SecretKey?.Trim();
        if (!string.IsNullOrEmpty(entered) && KeyError(entered) is { } keyError) return Ok(new StripeTestResult(false, Error: keyError));
        var key = string.IsNullOrEmpty(entered) ? stripe.Current.SecretKey : entered;
        if (key == null) return Ok(new StripeTestResult(false, Error: L.T("admin.stripe.keyMissing")));

        try
        {
            var account = await client.GetAccountAsync(key, ct);
            return Ok(new StripeTestResult(true, account.Name ?? account.Id, StripeConfig.IsLiveKey(key), account.ChargesEnabled));
        }
        catch (StripeException ex)
        {
            logger.LogWarning("Stripe-Verbindungstest fehlgeschlagen ({Failure}, HTTP {Status}, {Code}).", ex.Failure, ex.StatusCode, ex.Code);
            // Meldungen von Stripe (z. B. ungültiger Schlüssel) gehen an den Admin weiter, sie enthalten den Schlüssel nicht
            return Ok(new StripeTestResult(false, LiveMode: StripeConfig.IsLiveKey(key), Error: ex.Failure switch
            {
                StripeFailure.Api => ex.Message,
                StripeFailure.Network => L.T("admin.stripe.unreachable"),
                _ => L.T("admin.stripe.invalidResponse"),
            }));
        }
    }

    /// <summary>Für den Event-Editor (Zahlungsart "Online-Zahlung"): Ist Stripe eingerichtet und eingeschaltet? Ohne Einzelheiten,
    /// deshalb für alle angemeldeten Konten.</summary>
    [Authorize]
    [HttpGet("available")]
    public IActionResult Available() => Ok(new { available = stripe.Current.CanCharge });

    static string? KeyError(string key)
    {
        if (key.StartsWith("pk_", StringComparison.Ordinal)) return L.T("admin.stripe.keyPublishable");
        return key.Length > MaxSecretLength || !SecretKeyPattern().IsMatch(key) ? L.T("admin.stripe.keyInvalid") : null;
    }

    async Task<object> StateAsync(CancellationToken ct)
    {
        var access = stripe.Current;
        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        return new
        {
            enabled = access.Enabled,
            // Lizenz schaltet Stripe frei (ohne Lizenzschlüssel immer); sonst gehen keine neuen Zahlungen
            licensed = access.Licensed,
            hasSecretKey = access.SecretKey != null,
            keyHint = StripeConfig.KeyHint(access.SecretKey),
            liveMode = access.LiveMode,
            hasWebhookSecret = access.WebhookSecret != null,
            // Wert stammt aus der Server-Konfiguration (Umgebung/Secret-Datei), nicht aus diesen Einstellungen
            secretKeyFromConfig = access.SecretKeyFromConfig,
            webhookSecretFromConfig = access.WebhookSecretFromConfig,
            webhookUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]) + WebhookPath,
            webhookEvents = StripePayments.WebhookEvents,
        };
    }
}

public record StripeSettingsRequest(bool Enabled, string? SecretKey = null, string? WebhookSecret = null, bool ClearSecretKey = false, bool ClearWebhookSecret = false);
public record StripeTestRequest(string? SecretKey = null);
public record StripeTestResult(bool Ok, string? AccountName = null, bool? LiveMode = null, bool? ChargesEnabled = null, string? Error = null);
