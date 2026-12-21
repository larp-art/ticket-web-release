using System.Text.RegularExpressions;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using LarpArt.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Einstellungen → R2-Buckets: Zugang zum Bildspeicher der Galerien (Cloudflare R2 oder ein anderer S3-Anbieter), im laufenden
/// Betrieb änderbar. Jeder Wert ist optional: Leer gilt der Wert aus der Server-Konfiguration (.env, Secret-Dateien). Die
/// Schlüssel liegen verschlüsselt in SiteSettings und werden nie zurückgegeben, nur ob sie gesetzt sind und Anfang und Ende
/// zum Wiedererkennen. Nach jeder Änderung gilt der neue Stand sofort (<see cref="ObjectStorageConfig.ApplyAsync"/>).
/// </summary>
[ApiController]
[Route("api/settings/storage")]
[Authorize(Roles = "Admin")]
public partial class StorageSettingsController(
    AppDbContext db,
    ObjectStorageConfig storage,
    IHttpClientFactory http,
    ILogger<StorageSettingsController> logger) : ControllerBase
{
    const int MaxUrlLength = 255;

    // Cloudflare-Account-IDs: 32 Hex-Zeichen
    [GeneratedRegex(@"\A[0-9a-fA-F]{32}\z")]
    private static partial Regex AccountIdPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9-]{1,40}\z")]
    private static partial Regex RegionPattern();

    // Nur Zeichen, die in Schlüsseln der Anbieter vorkommen: nichts, was eine Kopfzeile der Anfrage verändern könnte
    [GeneratedRegex(@"\A[A-Za-z0-9+/=_\-]{8,128}\z")]
    private static partial Regex AccessKeyPattern();

    [GeneratedRegex(@"\A[\x21-\x7E]{8,256}\z")]
    private static partial Regex SecretKeyPattern();

    // Bucket-Namen nach den S3-Regeln (klein, Ziffern, Punkt, Bindestrich)
    [GeneratedRegex(@"\A[a-z0-9][a-z0-9.\-]{1,61}[a-z0-9]\z")]
    private static partial Regex BucketPattern();

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) => Ok(await StateAsync(ct));

    /// <summary>Speichert den Zugang. Leere Felder = Wert aus der Server-Konfiguration; leere Schlüsselfelder = unverändert,
    /// entfernt wird ausdrücklich mit ClearAccessKey bzw. ClearSecretKey. Ergibt das keinen vollständigen Zugang, wird nichts
    /// gespeichert.</summary>
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] StorageSettingsRequest request, CancellationToken ct)
    {
        var current = await storage.LoadAsync(db, ct);
        var (next, error) = Merge(current, request);
        if (error != null) return BadRequest(new { error });

        // Erst prüfen, dann speichern: ein unvollständiger Zugang würde alle Galerien ohne Bilder lassen. Alles leer (zurück zur
        // Server-Konfiguration) geht immer.
        if (!next.IsEmpty && ObjectStorageOptions.Resolve(storage.ServerConfiguration, next) is { Options: null, Error: var reason })
            return BadRequest(new { error = Incomplete(reason) });

        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings == null)
        {
            settings = new SiteSettings { Id = Guid.NewGuid() };
            db.SiteSettings.Add(settings);
        }
        settings.StorageProvider = next.Provider;
        settings.StorageAccountId = next.AccountId;
        settings.StorageEndpoint = next.Endpoint;
        settings.StorageRegion = next.Region;
        settings.StoragePublicBaseUrl = next.PublicBaseUrl;
        settings.StorageForcePathStyle = next.ForcePathStyle;
        // Unverändert bleibt auch die verschlüsselte Form unverändert (kein neues Verschlüsseln bei jedem Speichern)
        if (next.AccessKey != current?.AccessKey || settings.StorageAccessKeyEncrypted == null)
            settings.StorageAccessKeyEncrypted = next.AccessKey == null ? null : storage.Protect(next.AccessKey, SiteSettings.StorageAccessKeyProtectorPurpose);
        if (next.SecretKey != current?.SecretKey || settings.StorageSecretKeyEncrypted == null)
            settings.StorageSecretKeyEncrypted = next.SecretKey == null ? null : storage.Protect(next.SecretKey, SiteSettings.StorageSecretKeyProtectorPurpose);

        await db.SaveChangesAsync(ct);
        await storage.ApplyAsync(db, CancellationToken.None);
        logger.LogInformation("Bildspeicher-Einstellungen geändert: Anbieter {Provider}, Schlüssel {KeyHint}.",
            next.Provider ?? "Server-Konfiguration", ObjectStorageConfig.KeyHint(next.AccessKey) ?? "Server-Konfiguration");
        return Ok(await StateAsync(ct));
    }

    /// <summary>
    /// Verbindungstest mit den eingegebenen Werten (ohne sie zu speichern), sonst mit dem gespeicherten Stand: liest aus jedem
    /// Bucket der Galerien und aus dem eingegebenen Bucket höchstens ein Objekt und ruft ein Bild einer öffentlichen Galerie
    /// über die öffentliche Adresse ab. Antwortet immer mit 200 und dem Ergebnis, damit die Seite den Grund zeigen kann.
    /// </summary>
    [HttpPost("test")]
    public async Task<IActionResult> Test([FromBody] StorageTestRequest request, CancellationToken ct)
    {
        // Ohne Eingaben gilt der gespeicherte Stand; mit Eingaben ersetzen sie ihn wie beim Speichern
        var current = await storage.LoadAsync(db, ct);
        var (next, error) = request.Settings == null ? (current ?? new StoredStorageSettings(), null) : Merge(current, request.Settings);
        if (error != null) return Ok(new StorageTestResult(false, error));
        var bucket = request.Bucket?.Trim();
        if (!string.IsNullOrEmpty(bucket) && !BucketPattern().IsMatch(bucket)) return Ok(new StorageTestResult(false, L.T("admin.storage.bucketInvalid")));

        var (options, reason) = ObjectStorageOptions.Resolve(storage.ServerConfiguration, next);
        if (options == null) return Ok(new StorageTestResult(false, Incomplete(reason)));

        var names = (await GalleryBucketsAsync(ct)).Select(b => b.Name).ToList();
        if (!string.IsNullOrEmpty(bucket) && !names.Contains(bucket)) names.Add(bucket);
        if (names.Count == 0) return Ok(new StorageTestResult(false, L.T("admin.storage.noBucketToTest")));

        var buckets = new List<StorageBucketTest>();
        foreach (var name in names)
        {
            var code = await S3ObjectStorageService.ProbeBucketAsync(options, name, ct);
            if (code != null) logger.LogWarning("Bildspeicher-Test: Bucket {Bucket} nicht lesbar ({Code}).", name, code);
            buckets.Add(new StorageBucketTest(name, code == null, code == null ? null : ProbeError(code)));
        }
        var publicCheck = await PublicCheckAsync(options, ct);
        return Ok(new StorageTestResult(buckets.All(b => b.Ok) && publicCheck.Ok != false, null, buckets, publicCheck));
    }

    /// <summary>Übernimmt die Anfrage in den gespeicherten Stand und prüft jedes Feld. Leere Texte = Server-Konfiguration.</summary>
    static (StoredStorageSettings Next, string? Error) Merge(StoredStorageSettings? current, StorageSettingsRequest r)
    {
        current ??= new StoredStorageSettings();
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        var provider = Clean(r.Provider)?.ToLowerInvariant();
        if (provider is not (null or StoredStorageSettings.Cloudflare or StoredStorageSettings.S3))
            return (current, L.T("admin.storage.providerInvalid"));
        var accountId = Clean(r.AccountId);
        if (accountId != null && !AccountIdPattern().IsMatch(accountId)) return (current, L.T("admin.storage.accountIdInvalid"));
        var endpoint = Clean(r.Endpoint);
        if (endpoint != null && UrlError(endpoint) is { } endpointError) return (current, L.T("admin.storage.endpointInvalid", ("reason", endpointError)));
        var region = Clean(r.Region);
        if (region != null && !RegionPattern().IsMatch(region)) return (current, L.T("admin.storage.regionInvalid"));
        var publicBaseUrl = Clean(r.PublicBaseUrl);
        if (publicBaseUrl != null && UrlError(publicBaseUrl) is { } publicError) return (current, L.T("admin.storage.publicBaseUrlInvalid", ("reason", publicError)));
        var accessKey = Clean(r.AccessKey);
        if (accessKey != null && !AccessKeyPattern().IsMatch(accessKey)) return (current, L.T("admin.storage.accessKeyInvalid"));
        var secretKey = Clean(r.SecretKey);
        if (secretKey != null && !SecretKeyPattern().IsMatch(secretKey)) return (current, L.T("admin.storage.secretKeyInvalid"));

        return (new StoredStorageSettings(provider, accountId,
            // Die S3-Adresse gilt nur beim anderen Anbieter; bei Cloudflare bleibt sie nicht still gespeichert
            provider == StoredStorageSettings.Cloudflare ? null : endpoint,
            provider == StoredStorageSettings.Cloudflare ? null : region,
            publicBaseUrl?.TrimEnd('/'), r.ForcePathStyle,
            r.ClearAccessKey ? null : accessKey ?? current.AccessKey,
            r.ClearSecretKey ? null : secretKey ?? current.SecretKey), null);
    }

    /// <summary>Nur vollständige http(s)-Adressen ohne Anmeldedaten, Abfrage oder Anker; null = in Ordnung.</summary>
    static string? UrlError(string value)
    {
        if (value.Length > MaxUrlLength) return L.T("admin.storage.urlTooLong");
        if (!Uri.TryCreate(value.Contains("://") ? value : "https://" + value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return L.T("admin.storage.urlNotHttp");
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return L.T("admin.storage.urlExtras");
        return null;
    }

    /// <summary>Grund für einen unvollständigen Zugang in Worten der Seite statt der Konfigurationsnamen.</summary>
    static string Incomplete(string? reason) => L.T("admin.storage.incomplete", ("field", reason switch
    {
        { } r when r.Contains("AccountId") => L.T("admin.storage.fieldAccountId"),
        { } r when r.Contains("Endpoint") => L.T("admin.storage.fieldEndpoint"),
        { } r when r.Contains("PublicBaseUrl") => L.T("admin.storage.fieldPublicBaseUrl"),
        { } r when r.Contains("AccessKey") => L.T("admin.storage.fieldAccessKey"),
        { } r when r.Contains("SecretKey") => L.T("admin.storage.fieldSecretKey"),
        _ => reason ?? "",
    }));

    static string ProbeError(string code) => code switch
    {
        "AccessDenied" => L.T("admin.storage.probeAccessDenied"),
        "NoSuchBucket" => L.T("admin.storage.probeNoSuchBucket"),
        "InvalidAccessKeyId" => L.T("admin.storage.probeInvalidAccessKey"),
        "SignatureDoesNotMatch" => L.T("admin.storage.probeSignature"),
        S3ObjectStorageService.Unreachable => L.T("admin.storage.probeUnreachable"),
        _ => L.T("admin.storage.probeOther", ("code", code)),
    };

    /// <summary>Erstes Bild einer öffentlichen Galerie über die öffentliche Adresse abrufen. Ok null = nichts zum Prüfen.</summary>
    async Task<StoragePublicCheck> PublicCheckAsync(ObjectStorageOptions options, CancellationToken ct)
    {
        var key = await db.GalleryImages.AsNoTracking()
            .Where(i => !i.Gallery.PrivateImages)
            .OrderBy(i => i.Gallery.CreatedAt).ThenBy(i => i.SortOrder)
            .Select(i => i.ThumbKey ?? i.ObjectKey)
            .FirstOrDefaultAsync(ct);
        if (key == null) return new StoragePublicCheck(null, null);

        var url = $"{options.PublicBaseUrl.TrimEnd('/')}/{key}";
        try
        {
            var client = http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(8);
            using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, url), ct);
            return new StoragePublicCheck(response.IsSuccessStatusCode, url, response.IsSuccessStatusCode ? null : $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new StoragePublicCheck(false, url, L.T("admin.storage.probeUnreachable"));
        }
    }

    async Task<List<StorageBucketUse>> GalleryBucketsAsync(CancellationToken ct) =>
        (await db.Galleries.AsNoTracking()
            .Where(g => g.R2Bucket != "")
            .Select(g => new { g.R2Bucket, g.PrivateImages })
            .ToListAsync(ct))
        .GroupBy(g => g.R2Bucket.Trim())
        .Select(g => new StorageBucketUse(g.Key, g.Count(), g.Count(x => x.PrivateImages)))
        .OrderBy(b => b.Name, StringComparer.Ordinal)
        .ToList();

    async Task<object> StateAsync(CancellationToken ct)
    {
        var stored = await storage.LoadAsync(db, ct) ?? new StoredStorageSettings();
        // Was ohne die Einstellungen gälte: für die Hinweise „aus der Server-Konfiguration“
        var server = storage.ServerConfiguration;
        static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var serverEndpoint = Blank(server["ObjectStorage:Endpoint"]);
        var serverAccessKey = Blank(server["ObjectStorage:AccessKey"]) ?? Blank(server["Cloudflare:R2AccessKey"]);
        var serverSecretKey = Blank(server["ObjectStorage:SecretKey"]) ?? Blank(server["Cloudflare:R2SecretKey"]);
        var access = storage.Access;
        var effective = access.Options;

        return new
        {
            // Gespeicherte Werte (null = nicht gesetzt, es gilt der Server-Wert)
            provider = stored.Provider,
            accountId = stored.AccountId,
            endpoint = stored.Endpoint,
            region = stored.Region,
            publicBaseUrl = stored.PublicBaseUrl,
            forcePathStyle = stored.ForcePathStyle,
            hasAccessKey = stored.AccessKey != null,
            accessKeyHint = ObjectStorageConfig.KeyHint(stored.AccessKey),
            hasSecretKey = stored.SecretKey != null,
            // Werte aus der Server-Konfiguration (ohne Geheimnisse)
            server = new
            {
                provider = serverEndpoint == null ? StoredStorageSettings.Cloudflare : StoredStorageSettings.S3,
                accountId = Blank(server["Cloudflare:AccountId"]),
                endpoint = serverEndpoint,
                region = Blank(server["ObjectStorage:Region"]),
                publicBaseUrl = Blank(server["ObjectStorage:PublicBaseUrl"]) ?? Blank(server["Cloudflare:R2PublicBaseUrl"]),
                hasAccessKey = serverAccessKey != null,
                accessKeyHint = ObjectStorageConfig.KeyHint(serverAccessKey),
                hasSecretKey = serverSecretKey != null,
            },
            // Was gerade gilt
            effective = new
            {
                configured = effective != null,
                error = effective == null ? Incomplete(access.Error) : null,
                provider = effective == null ? null : effective.Neutral ? StoredStorageSettings.S3 : StoredStorageSettings.Cloudflare,
                endpoint = effective?.Endpoint,
                publicBaseUrl = effective?.PublicBaseUrl,
                hasKeys = effective != null && effective.AccessKey != "" && effective.SecretKey != "",
            },
            buckets = await GalleryBucketsAsync(ct),
        };
    }
}

public record StorageSettingsRequest(string? Provider = null, string? AccountId = null, string? Endpoint = null, string? Region = null,
    string? PublicBaseUrl = null, bool? ForcePathStyle = null, string? AccessKey = null, string? SecretKey = null,
    bool ClearAccessKey = false, bool ClearSecretKey = false);
public record StorageTestRequest(StorageSettingsRequest? Settings = null, string? Bucket = null);
public record StorageBucketUse(string Name, int Galleries, int PrivateGalleries);
public record StorageBucketTest(string Name, bool Ok, string? Error = null);
public record StoragePublicCheck(bool? Ok, string? Url, string? Error = null);
public record StorageTestResult(bool Ok, string? Error = null, List<StorageBucketTest>? Buckets = null, StoragePublicCheck? PublicCheck = null);
