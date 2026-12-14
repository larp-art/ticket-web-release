using Amazon.S3;
using Amazon.S3.Model;
using LarpArt.Application.Interfaces;
using Microsoft.Extensions.Configuration;

namespace LarpArt.Infrastructure.Services;

/// <summary>
/// Bildspeicher der Galerien über die S3-Schnittstelle: Cloudflare R2 (Vorgabe) oder ein anderer S3-kompatibler Anbieter,
/// siehe <see cref="ObjectStorageOptions"/>. Die Schnittstelle heißt aus der Zeit, als es nur R2 gab, weiter IR2StorageService.
/// </summary>
public class S3ObjectStorageService : IR2StorageService
{
    private readonly AmazonS3Client _s3;
    private readonly string _publicBaseUrl;

    public S3ObjectStorageService(IConfiguration config) : this(ObjectStorageOptions.From(config)) { }

    public S3ObjectStorageService(ObjectStorageOptions options)
    {
        _publicBaseUrl = options.PublicBaseUrl;
        _s3 = new AmazonS3Client(options.AccessKey, options.SecretKey, ClientConfig(options));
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
        $"{_publicBaseUrl.TrimEnd('/')}/{objectKey}";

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
            var response = await _s3.ListObjectsV2Async(request, ct);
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
        var response = await _s3.GetObjectAsync(bucket, key, ct);
        return (response.ResponseStream, response.Headers.ContentType ?? "application/octet-stream");
    }

    public async Task<string> GenerateAndUploadThumbnailAsync(string bucket, string objectKey, string thumbKey, int maxWidth = 480, CancellationToken ct = default)
    {
        var getResp = await _s3.GetObjectAsync(bucket, objectKey, ct);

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
        await _s3.PutObjectAsync(putRequest, ct);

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
        await _s3.CopyObjectAsync(req, ct);
    }

    private static bool IsImageKey(string key)
    {
        var ext = Path.GetExtension(key).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif";
    }
}
