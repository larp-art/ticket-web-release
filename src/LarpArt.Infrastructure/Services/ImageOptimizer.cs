namespace LarpArt.Infrastructure.Services;

// Hochgeladene Bilder auf höchstens 1920 px verkleinern und neu kodieren (Qualität 85, Format nach Endung). Dabei wird
// nach EXIF gedreht und alle Metadaten außer dem Farbprofil entfernt (u. a. GPS-Position aus Handyfotos).
public static class ImageOptimizer
{
    private const int MaxDimension = 1920;

    private static readonly HashSet<string> OptimizableExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    public static bool ShouldOptimize(string ext) =>
        OptimizableExtensions.Contains(ext.ToLowerInvariant());

    /// <exception cref="InvalidImageException">Kein gültiges Bild in einem erlaubten Format oder zu groß.</exception>
    public static async Task<(Stream Stream, long Size)> OptimizeAsync(
        Stream input, string ext, CancellationToken ct = default)
    {
        var data = await ImageDecoding.ReadAllAsync(input, ct);
        var bytes = await ImageDecoding.RunAsync(() =>
        {
            // Nur WebP kann Animationen speichern, sonst reicht der erste Frame.
            using var image = ImageDecoding.Open(data, animated: ext.Equals(".webp", StringComparison.OrdinalIgnoreCase));
            using var shrunk = ImageDecoding.Shrink(image, MaxDimension, MaxDimension);
            return ImageDecoding.Save(shrunk, ext);
        }, ct);
        return (new MemoryStream(bytes, writable: false), bytes.Length);
    }
}
