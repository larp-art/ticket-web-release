using System.Security.Cryptography;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using LarpArt.PluginContracts.Licensing;

namespace LarpArt.Api.Services;

/// <summary>Wirksamer Stripe-Zugang. <see cref="SecretKey"/> und <see cref="WebhookSecret"/> stehen hier auch dann, wenn Stripe
/// ausgeschaltet oder nicht (mehr) lizenziert ist: Eine schon begonnene Zahlung wird trotzdem noch verbucht. Neue Zahlungen nur
/// mit <see cref="CanCharge"/>.</summary>
public sealed record StripeAccess(bool Enabled, string? SecretKey, string? WebhookSecret, bool SecretKeyFromConfig = false, bool WebhookSecretFromConfig = false,
    bool Licensed = false)
{
    public static readonly StripeAccess None = new(false, null, null);

    public bool CanCharge => Enabled && Licensed && SecretKey != null;
    public bool LiveMode => StripeConfig.IsLiveKey(SecretKey);
}

/// <summary>
/// Stripe-Zugang aus den Einstellungen (SiteSettings, verschlüsselt): hält den wirksamen Stand im Speicher und schreibt ihn für
/// Addons mit eigener Bezahlung (z. B. Shop) in die IConfiguration, weil Addons keine Typen des Kerns kennen:
/// <c>Stripe:SecretKey</c> (nur wenn Stripe eingeschaltet ist und ein Schlüssel vorliegt, sonst leer) und
/// <c>Stripe:WebhookConfigured</c> ("true"/"false"). Das Signaturgeheimnis des Webhooks bleibt im Kern; geprüfte Ereignisse
/// reicht er weiter (LarpArt.Api.Plugins.PluginStripeEvents).
/// <see cref="ApplyAsync"/> läuft beim Start (Program.cs) und nach jeder Änderung (StripeSettingsController), Änderungen wirken
/// also ohne Neustart.
/// <para>Singleton, beim Start vor dem ersten <see cref="ApplyAsync"/> erzeugt: merkt sich einen vorab per Umgebung oder
/// Secret-Datei gesetzten Zugang (<c>Stripe:SecretKey</c>, <c>Stripe:WebhookSecret</c>). Er gilt, solange in den Einstellungen
/// nichts steht. Ein- und ausgeschaltet wird immer in den Einstellungen.</para>
/// </summary>
public sealed class StripeConfig(IConfiguration config, IDataProtectionProvider dataProtection, ILogger<StripeConfig> logger,
    ILicenseStatus? license = null, IHostEnvironment? environment = null)
{
    /// <summary>
    /// Freischaltung in der Lizenz. Stripe gehört zum Kern, ist aber standardmäßig aus und wird je Instanz auf dem Lizenzserver
    /// eingeschaltet: Die gültige Lizenz muss "Stripe" ausdrücklich nennen. Der Platzhalter "*" (Probephase, alle Addons) zählt
    /// nicht, ohne Lizenzschlüssel ist Stripe aus. Einzige Ausnahme: Entwicklungsumgebung ohne Schlüssel (lokales Testen).
    /// </summary>
    public const string LicenseKey = "Stripe";

    public const string SecretKeyConfigKey = "Stripe:SecretKey";
    public const string WebhookConfiguredConfigKey = "Stripe:WebhookConfigured";
    const string WebhookSecretConfigKey = "Stripe:WebhookSecret";

    private readonly (string? SecretKey, string? WebhookSecret) _initial = (Clean(config[SecretKeyConfigKey]), Clean(config[WebhookSecretConfigKey]));
    // Lesen und Schreiben als Einheit: Nach zwei gleichzeitigen Änderungen gilt der zuletzt gespeicherte Stand
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile StripeAccess _current = StripeAccess.None;

    public StripeAccess Current => _current;

    /// <summary>Erlaubt die Lizenz Stripe gerade? Liest nur den Stand im Speicher (LicenseGuard), nie das Netz.</summary>
    public bool IsLicensed => Allows(license, environment?.IsDevelopment() == true);

    /// <summary>Regel für <see cref="IsLicensed"/>, siehe <see cref="LicenseKey"/>.</summary>
    public static bool Allows(ILicenseStatus? license, bool development)
    {
        if (license == null || !license.KeyConfigured) return development;
        return license.CoreValid && license.EntitledAddonKeys.Any(k => string.Equals(k, LicenseKey, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Lizenzstand übernehmen, wenn er sich seit dem letzten Mal geändert hat (StripeLicenseWatcher, jede Minute): Neue Zahlungen
    /// und der Zugang für Addons folgen der Lizenz ohne Neustart.
    /// </summary>
    public async Task RefreshLicenseAsync(CancellationToken ct = default)
    {
        if (_current.Licensed == IsLicensed) return;
        await _lock.WaitAsync(ct);
        try
        {
            var access = _current with { Licensed = IsLicensed };
            _current = access;
            Publish(access);
            logger.LogInformation("Stripe: Lizenz {State}.", access.Licensed ? "schaltet Stripe frei" : "schaltet Stripe nicht frei, neue Zahlungen sind aus");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Gibt es einen Schlüssel aus der Server-Konfiguration, der ohne gespeicherten Schlüssel gilt?</summary>
    public bool HasConfiguredSecretKey => _initial.SecretKey != null;

    public async Task ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var stored = await db.SiteSettings.AsNoTracking()
                .Select(s => new { s.StripeEnabled, s.StripeSecretKeyEncrypted, s.StripeWebhookSecretEncrypted })
                .FirstOrDefaultAsync(ct);
            var secretKey = Unprotect(stored?.StripeSecretKeyEncrypted, SiteSettings.StripeSecretKeyProtectorPurpose);
            var webhookSecret = Unprotect(stored?.StripeWebhookSecretEncrypted, SiteSettings.StripeWebhookSecretProtectorPurpose);
            var access = new StripeAccess(stored?.StripeEnabled ?? false, secretKey ?? _initial.SecretKey, webhookSecret ?? _initial.WebhookSecret,
                SecretKeyFromConfig: secretKey == null && _initial.SecretKey != null,
                WebhookSecretFromConfig: webhookSecret == null && _initial.WebhookSecret != null,
                Licensed: IsLicensed);
            _current = access;
            Publish(access);
        }
        finally
        {
            _lock.Release();
        }
    }

    // Für Addons: Schlüssel nur, solange neue Zahlungen erlaubt sind (eingeschaltet, lizenziert, Schlüssel da)
    void Publish(StripeAccess access)
    {
        config[SecretKeyConfigKey] = access.CanCharge ? access.SecretKey : null;
        config[WebhookConfiguredConfigKey] = access.CanCharge && access.WebhookSecret != null ? "true" : "false";
        // Das Signaturgeheimnis brauchen Addons nicht: Die Signatur prüft der Kern
        config[WebhookSecretConfigKey] = null;
    }

    /// <summary>Live-Schlüssel (echtes Geld) oder Testschlüssel?</summary>
    public static bool IsLiveKey(string? key) =>
        key != null && (key.StartsWith("sk_live_", StringComparison.Ordinal) || key.StartsWith("rk_live_", StringComparison.Ordinal));

    /// <summary>Zum Wiedererkennen in den Einstellungen: Anfang bis zur Betriebsart und die letzten vier Zeichen ("sk_test_…abcd").</summary>
    public static string? KeyHint(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        var first = key.IndexOf('_');
        var second = first < 0 ? -1 : key.IndexOf('_', first + 1);
        var prefix = second is > 0 and <= 10 ? key[..(second + 1)] : key[..Math.Min(3, key.Length)];
        // Bei sehr kurzen (also ungültigen) Werten kein Ende zeigen, es wäre fast der ganze Wert
        return key.Length >= prefix.Length + 12 ? $"{prefix}…{key[^4..]}" : $"{prefix}…";
    }

    static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    string? Unprotect(string? encrypted, string purpose)
    {
        if (string.IsNullOrEmpty(encrypted)) return null;
        try
        {
            return Clean(dataProtection.CreateProtector(purpose).Unprotect(encrypted));
        }
        catch (CryptographicException ex)
        {
            logger.LogError(ex, "Stripe: gespeicherter Wert ({Purpose}) nicht entschlüsselbar (Data-Protection-Schlüssel verloren?). Bitte in den Einstellungen neu eintragen.", purpose);
            return null;
        }
    }
}

/// <summary>Übernimmt Änderungen der Lizenz (LicenseGuard prüft im Hintergrund) in <see cref="StripeConfig"/>, ohne Neustart.</summary>
public sealed class StripeLicenseWatcher(StripeConfig stripe) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            await stripe.RefreshLicenseAsync(stoppingToken);
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
