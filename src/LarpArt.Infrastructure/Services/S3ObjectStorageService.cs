using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using LarpArt.Application.Interfaces;

namespace LarpArt.Infrastructure.Services;

/// <summary>
/// Bildspeicher der Galerien über die S3-Schnittstelle: Cloudflare R2 (Vorgabe) oder ein anderer S3-kompatibler Anbieter,
/// siehe <see cref="ObjectStorageOptions"/>. Die Schnittstelle heißt aus der Zeit, als es nur R2 gab, weiter IR2StorageService.
/// <para>Der Zugang kommt bei jedem Zugriff aus <see cref="ObjectStorageAccess"/>: Nach einer Änderung in den Einstellungen
/// (Einstellungen → R2-Buckets) entsteht beim nächsten Zugriff ein neuer Client, ohne Neustart. Der alte wird nicht
/// geschlossen, weil laufende Anfragen ihn noch benutzen können; er geht mit ihnen.</para>
/// <para>Ohne vollständigen Zugang entsteht der Dienst trotzdem: Öffentliche und signierte Adressen sind dann leer, Zugriffe auf
/// den Speicher scheitern mit dem Grund. So zeigt eine Instanz ohne Galerien keine Serverfehler.</para>
/// </summary>
public class S3ObjectStorageService : IR2StorageService
{
    sealed record Connection(ObjectStorageOptions Options, AmazonS3Client Client);

    private readonly ObjectStorageAccess _access;
    private volatile Connection? _connection;

    public S3ObjectStorageService(ObjectStorageAccess access) => _access = access;

    public S3ObjectStorageService(ObjectStorageOptions options) : this(new ObjectStorageAccess(options)) { }

    /// <summary>Client zum gerade wirksamen Zugang; ein neuer, sobald sich der Zugang geändert hat.</summary>
    AmazonS3Client Client()
    {
        var options = _access.Options ?? throw new InvalidOperationException($"Image storage is not set up: {_access.Error}");
        var connection = _connection;
        if (connection == null || connection.Options != options)
        {
            connection = new Connection(options, CreateClient(options));
            _connection = connection;
        }
        return connection.Client;
    }

    public static AmazonS3Client CreateClient(ObjectStorageOptions options) =>
        new(options.AccessKey, options.SecretKey, ClientConfig(options));

    /// <summary>Kennung für „nicht erreichbar“ in <see cref="ProbeBucketAsync"/> (kein Code des Anbieters).</summary>
    public const string Unreachable = "Unreachable";

    /// <summary>
    /// Verbindungstest für Einstellungen → R2-Buckets: listet höchstens ein Objekt des Buckets mit dem angegebenen Zugang, ohne
    /// ihn zu übernehmen. null = Lesen geht; sonst der Fehlercode des Anbieters (z. B. AccessDenied, NoSuchBucket,
    /// InvalidAccessKeyId, SignatureDoesNotMatch) oder <see cref="Unreachable"/>. Kurze Wartezeit, keine Wiederholung.
    /// </summary>
    public static async Task<string?> ProbeBucketAsync(ObjectStorageOptions options, string bucket, CancellationToken ct = default)
    {
        var config = ClientConfig(options);
        config.Timeout = TimeSpan.FromSeconds(10);
        config.MaxErrorRetry = 0;
        try
        {
            using var client = new AmazonS3Client(options.AccessKey, options.SecretKey, config);
            await client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, MaxKeys = 1 }, ct);
            return null;
        }
        catch (Amazon.Runtime.AmazonServiceException ex) when (!string.IsNullOrEmpty(ex.ErrorCode))
        {
            return ex.ErrorCode;
        }
        catch (Amazon.Runtime.AmazonServiceException ex) when (ex.StatusCode != 0)
        {
            return $"HTTP {(int)ex.StatusCode}";
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Netz, Zeitüberschreitung, Adresse nicht auflösbar, Zertifikat: für den Admin alles „nicht erreichbar“
            return Unreachable;
        }
    }

    /// <summary>Einstellungen des S3-Clients aus den Zugangsdaten (eigene Methode, damit Tests sie ohne Netz prüfen können).</summary>
    public static AmazonS3Config ClientConfig(ObjectStorageOptions options)
    {
        var s3Config = new AmazonS3Config
        {
            ServiceURL = options.Endpoint,
            ForcePathStyle = options.ForcePathStyle,
        };
        if (options.Neutral)
        {
            // Region, mit der die Anfragen signiert werden: manche Anbieter verlangen ihre eigene (z. B. fr-par, gra, fsn1)
            if (options.Region != null) s3Config.AuthenticationRegion = options.Region;
            // Neuere AWS-SDKs hängen jeder Anfrage Prüfsummen an, die viele S3-kompatible Anbieter ablehnen. Nur senden, wenn
            // der Vorgang sie verlangt. Der bisherige Cloudflare-Weg bleibt, wie er ist.
            s3Config.RequestChecksumCalculation = Amazon.Runtime.RequestChecksumCalculation.WHEN_REQUIRED;
            s3Config.ResponseChecksumValidation = Amazon.Runtime.ResponseChecksumValidation.WHEN_REQUIRED;
        }
        return s3Config;
    }

    public string GetPublicUrl(string objectKey) =>
        _access.Options is { } options ? $"{options.PublicBaseUrl.TrimEnd('/')}/{objectKey}" : string.Empty;

    // Signiert lokal, ohne Anfrage an den Anbieter. Der Link führt über die S3-Adresse des Anbieters, nicht über die öffentliche
    // Domain; er gilt nur für GET und nur bis zum Ablauf.
    public string GetSignedUrl(string bucket, string objectKey, TimeSpan lifetime)
    {
        // Ohne Region wählt das SDK für signierte Links das alte Verfahren SigV2, das R2 und viele andere Anbieter ablehnen
        AWSConfigsS3.UseSignatureVersion4 = true;
        if (_access.Options == null) return string.Empty;
        return Client().GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = objectKey,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime),
        });
    }

    public async Task<List<string>> ListObjectKeysAsync(string bucket, string prefix, CancellationToken ct = default)
    {
        var keys = new List<string>();
        string? continuationToken = null;

        do
        {
            var request = new ListObjectsV2Request
            {
                BucketName = bucket,
                Prefix = prefix.TrimEnd('/') + '/',
                ContinuationToken = continuationToken,
            };
            var response = await Client().ListObjectsV2Async(request, ct);
            foreach (var obj in response.S3Objects)
            {
                var key = obj.Key;
                if (IsImageKey(key))
                    keys.Add(key);
            }
            continuationToken = response.NextContinuationToken;
        }
        while (continuationToken != null);

        return keys;
    }

    public async Task<(Stream stream, string contentType)> GetObjectStreamAsync(string bucket, string key, CancellationToken ct = default)
    {
        var response = await Client().GetObjectAsync(bucket, key, ct);
        return (response.ResponseStream, response.Headers.ContentType ?? "application/octet-stream");
    }

    public async Task<string> GenerateAndUploadThumbnailAsync(string bucket, string objectKey, string thumbKey, int maxWidth = 480, CancellationToken ct = default)
    {
        var getResp = await Client().GetObjectAsync(bucket, objectKey, ct);

        var data = await ImageDecoding.ReadAllAsync(getResp.ResponseStream, ct);
        var thumb = await ImageDecoding.RunAsync(() =>
        {
            using var image = ImageDecoding.Open(data);
            using var shrunk = ImageDecoding.Shrink(image, maxWidth, ImageDecoding.MaxSide);
            return ImageDecoding.Save(shrunk, ".jpg");
        }, ct);
        using var thumbMs = new MemoryStream(thumb, writable: false);

        var putRequest = new PutObjectRequest
        {
            BucketName = bucket,
            Key = thumbKey,
            InputStream = thumbMs,
            ContentType = "image/jpeg",
            UseChunkEncoding = false, // Cloudflare R2 und andere S3-kompatible Anbieter können STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER nicht
        };
        putRequest.Headers.CacheControl = "public, max-age=31536000, immutable";
        await Client().PutObjectAsync(putRequest, ct);

        return thumbKey;
    }

    public async Task SetCacheControlAsync(string bucket, string key, string contentType, CancellationToken ct = default)
    {
        var req = new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = key,
            DestinationBucket = bucket,
            DestinationKey = key,
            MetadataDirective = S3MetadataDirective.REPLACE,
            ContentType = contentType,
        };
        req.Headers.CacheControl = "public, max-age=31536000, immutable";
        await Client().CopyObjectAsync(req, ct);
    }

    private static bool IsImageKey(string key)
    {
        var ext = Path.GetExtension(key).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif";
    }
}
