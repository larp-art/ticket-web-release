using Amazon.S3;
using Amazon.S3.Model;
using LarpArt.Application.Interfaces;
using Microsoft.Extensions.Configuration;

namespace LarpArt.Infrastructure.Services;

public class CloudflareR2Service : IR2StorageService
{
    private readonly AmazonS3Client _s3;
    private readonly string _publicBaseUrl;

    public CloudflareR2Service(IConfiguration config)
    {
        var accountId = config["Cloudflare:AccountId"] ?? throw new InvalidOperationException("Cloudflare:AccountId missing");
        var accessKey = config["Cloudflare:R2AccessKey"] ?? throw new InvalidOperationException("Cloudflare:R2AccessKey missing");
        var secretKey = config["Cloudflare:R2SecretKey"] ?? throw new InvalidOperationException("Cloudflare:R2SecretKey missing");
        _publicBaseUrl = config["Cloudflare:R2PublicBaseUrl"] ?? throw new InvalidOperationException("Cloudflare:R2PublicBaseUrl missing");

        var s3Config = new AmazonS3Config
        {
            ServiceURL = $"https://{accountId}.r2.cloudflarestorage.com",
            ForcePathStyle = true,
        };
        _s3 = new AmazonS3Client(accessKey, secretKey, s3Config);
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
            UseChunkEncoding = false, // Cloudflare R2 does not support STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER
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
