using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

/// <summary>
/// Bildspeicher der Galerien aus den Einstellungen (Einstellungen → R2-Buckets, SiteSettings, Schlüssel verschlüsselt) über der
/// Server-Konfiguration (.env, Secret-Dateien). <see cref="ApplyAsync"/> läuft beim Start (Program.cs) und nach jeder Änderung
/// (StorageSettingsController) und setzt den wirksamen Zugang in <see cref="ObjectStorageAccess"/>; der Speicherdienst nimmt ihn
/// beim nächsten Zugriff, ohne Neustart.
/// </summary>
public sealed class ObjectStorageConfig(IConfiguration config, IDataProtectionProvider dataProtection, ObjectStorageAccess access,
    ILogger<ObjectStorageConfig> logger)
{
    // Lesen und Setzen als Einheit: Nach zwei gleichzeitigen Änderungen gilt der zuletzt gespeicherte Stand
    private readonly SemaphoreSlim _lock = new(1, 1);

    public ObjectStorageAccess Access => access;

    /// <summary>Der Zugang allein aus der Server-Konfiguration, ohne die Einstellungen (für die Anzeige „aus der Server-Konfiguration“).</summary>
    public IConfiguration ServerConfiguration => config;

    public async Task ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var stored = await LoadAsync(db, ct);
            var (options, error) = ObjectStorageOptions.Resolve(config, stored);
            access.Set(options, error);
            if (options == null)
                logger.LogWarning("Bildspeicher nicht eingerichtet: {Reason}. Galerien können keine Bilder lesen.", error);
            else
                logger.LogInformation("Bildspeicher: {Endpoint}, öffentliche Adresse {PublicBaseUrl}, Schlüssel {KeyHint}.",
                    options.Endpoint, options.PublicBaseUrl, KeyHint(options.AccessKey) ?? "-");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Gespeicherter Stand mit entschlüsselten Schlüsseln; null, wenn es noch keine Einstellungen gibt.</summary>
    public async Task<StoredStorageSettings?> LoadAsync(AppDbContext db, CancellationToken ct = default)
    {
        var s = await db.SiteSettings.AsNoTracking()
            .Select(s => new
            {
                s.StorageProvider, s.StorageAccountId, s.StorageEndpoint, s.StorageRegion, s.StoragePublicBaseUrl, s.StorageForcePathStyle,
                s.StorageAccessKeyEncrypted, s.StorageSecretKeyEncrypted,
            })
            .FirstOrDefaultAsync(ct);
        if (s == null) return null;
        return new StoredStorageSettings(s.StorageProvider, s.StorageAccountId, s.StorageEndpoint, s.StorageRegion, s.StoragePublicBaseUrl,
            s.StorageForcePathStyle,
            Unprotect(s.StorageAccessKeyEncrypted, SiteSettings.StorageAccessKeyProtectorPurpose),
            Unprotect(s.StorageSecretKeyEncrypted, SiteSettings.StorageSecretKeyProtectorPurpose));
    }

    public string Protect(string value, string purpose) => dataProtection.CreateProtector(purpose).Protect(value);

    string? Unprotect(string? encrypted, string purpose)
    {
        if (string.IsNullOrEmpty(encrypted)) return null;
        try
        {
            return dataProtection.CreateProtector(purpose).Unprotect(encrypted);
        }
        catch (Exception ex)
        {
            // z. B. Data-Protection-Schlüssel verloren: dann gilt der Wert aus der Server-Konfiguration, die Seite zeigt es
            logger.LogError(ex, "Bildspeicher-Schlüssel aus den Einstellungen nicht lesbar ({Purpose}); es gilt die Server-Konfiguration.", purpose);
            return null;
        }
    }

    /// <summary>Anfang und Ende eines Schlüssels zum Wiedererkennen, z. B. „a1b2…9z8y“; kurze Schlüssel nur als „…“.</summary>
    public static string? KeyHint(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        key = key.Trim();
        return key.Length < 16 ? "…" : $"{key[..4]}…{key[^4..]}";
    }
}
