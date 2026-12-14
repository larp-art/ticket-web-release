namespace LarpArt.Application.Interfaces;

public interface IR2StorageService
{
    string GetPublicUrl(string objectKey);
    Task<List<string>> ListObjectKeysAsync(string bucket, string prefix, CancellationToken ct = default);
    Task<(Stream stream, string contentType)> GetObjectStreamAsync(string bucket, string key, CancellationToken ct = default);
    Task<string> GenerateAndUploadThumbnailAsync(string bucket, string objectKey, string thumbKey, int maxWidth = 480, CancellationToken ct = default);
    Task SetCacheControlAsync(string bucket, string key, string contentType, CancellationToken ct = default);
}
