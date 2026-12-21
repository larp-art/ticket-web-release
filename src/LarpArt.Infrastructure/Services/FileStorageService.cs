using LarpArt.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using LarpArt.Localization;

namespace LarpArt.Infrastructure.Services;

public class FileStorageService(IConfiguration config) : IFileStorageService
{
    private static readonly HashSet<string> AllowedExtensions = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

    private string UploadsRoot =>
        config["UploadsPath"] ?? Path.Combine(AppContext.BaseDirectory, "uploads");

    public async Task<string?> SaveImageAsync(Stream? stream, string? originalFileName, string subfolder, CancellationToken ct = default)
    {
        if (stream == null || string.IsNullOrWhiteSpace(originalFileName))
            return null;

        var ext = Path.GetExtension(originalFileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            return null;

        var dir = Path.Combine(UploadsRoot, subfolder);
        Directory.CreateDirectory(dir);

        var fileName = $"{Guid.NewGuid()}{ext}";
        var fullPath = Path.Combine(dir, fileName);

        try
        {
            await using var fileStream = File.Create(fullPath);
            if (ImageOptimizer.ShouldOptimize(ext))
            {
                var (optimized, _) = await ImageOptimizer.OptimizeAsync(stream, ext, ct);
                await optimized.CopyToAsync(fileStream, ct);
            }
            else
            {
                // GIF wird unverändert gespeichert (Animation bleibt), aber vorher vollständig geprüft.
                var data = await ImageDecoding.ReadAllAsync(stream, ct);
                if (await ImageDecoding.ValidateAsync(data, ct) != ImageKind.Gif)
                    throw new InvalidImageException(L.T("admin.media.image.notGif"));
                await fileStream.WriteAsync(data, ct);
            }
        }
        catch
        {
            // Unlesbares Bild o. Ä. (InvalidImageException): keine leere/halbe Datei zurücklassen
            try { File.Delete(fullPath); } catch { /* egal */ }
            throw;
        }

        return $"/uploads/{subfolder}/{fileName}";
    }

    public void TryDelete(string? relativeUrl)
    {
        if (string.IsNullOrWhiteSpace(relativeUrl)) return;

        try
        {
            var relativePart = relativeUrl.TrimStart('/').Replace("uploads/", "", StringComparison.OrdinalIgnoreCase);
            var fullPath = Path.GetFullPath(Path.Combine(UploadsRoot, relativePart));
            if (!fullPath.StartsWith(Path.GetFullPath(UploadsRoot), StringComparison.OrdinalIgnoreCase))
                return;
            if (File.Exists(fullPath))
                File.Delete(fullPath);
        }
        catch
        {
            // Löschfehler loggen wäre besser, aber nicht crashen
        }
    }
}
