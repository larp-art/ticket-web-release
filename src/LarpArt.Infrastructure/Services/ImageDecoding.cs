using NetVips;
using Vips = NetVips.NetVips;

namespace LarpArt.Infrastructure.Services;

/// <summary>Ein hochgeladenes Bild ist beschädigt, zu groß oder in keinem erlaubten Format.</summary>
public sealed class InvalidImageException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Zu viele Bytes oder Bildpunkte. Die Meldung nennt dann Größe und Grenze.</summary>
    public bool TooLarge { get; init; }

    /// <summary>Text für die Person, die das Bild hochgeladen hat, ohne technische Einzelheiten.</summary>
    public string UserMessage => TooLarge ? Message : "Das Bild konnte nicht gelesen werden. Erlaubt sind JPG, PNG, GIF und WebP.";
}

public enum ImageKind { Jpeg, Png, Gif, Webp }

// Hochgeladene Bilder lesen (libvips über NetVips). Das Format wird am Inhalt erkannt, nie an der Endung, und nur JPEG, PNG,
// GIF und WebP werden überhaupt gelesen: Alle anderen libvips-Leser (TIFF, SVG, PDF, HEIF, …) sind gesperrt, zusätzlich alle,
// die libvips selbst als nicht vertrauenswürdig führt. Jeder Leser wird gezielt aufgerufen, keine automatische Erkennung.
// Grenzen gegen Dekompressionsbomben: Pixelzahl aus dem Kopf VOR dem Dekodieren, bei Animationen für alle Frames zusammen,
// höchstens MaxFrames Frames, höchstens zwei Bilder gleichzeitig.
public static class ImageDecoding
{
    /// <summary>Höchstens so viele Bytes werden überhaupt eingelesen.</summary>
    public const long MaxBytes = 50L * 1024 * 1024;
    /// <summary>Obergrenze der Pixelzahl, bei Animationen für alle dekodierten Frames zusammen.</summary>
    public const long MaxPixels = 40_000_000;
    /// <summary>Längste Kante eines einzelnen Frames.</summary>
    public const int MaxSide = 16_384;
    /// <summary>Höchstens so viele Frames einer Animation; längere werden gekürzt.</summary>
    public const int MaxFrames = 200;

    private static readonly SemaphoreSlim Slots = new(2, 2);

    static ImageDecoding()
    {
        Vips.BlockUntrusted = true;
        Operation.Block("VipsForeignLoad", true);
        foreach (var loader in new[] { "VipsForeignLoadJpeg", "VipsForeignLoadPng", "VipsForeignLoadNsgif", "VipsForeignLoadWebp" })
            Operation.Block(loader, false);
        // Jeder Upload ist anders, der Operations-Cache brächte nichts und hielte nur Speicher fest.
        Cache.Max = 0;
        Cache.MaxMem = 0;
        Cache.MaxFiles = 0;
        Vips.Concurrency = 2;
    }

    /// <summary>Erkennt das Format an den ersten Bytes, null bei allem anderen.</summary>
    public static ImageKind? Detect(ReadOnlySpan<byte> d)
    {
        if (d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return ImageKind.Jpeg;
        if (d.Length >= 8 && d[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ImageKind.Png;
        if (d.Length >= 6 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F' && d[3] == '8' && (d[4] == '7' || d[4] == '9') && d[5] == 'a') return ImageKind.Gif;
        if (d.Length >= 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P') return ImageKind.Webp;
        return null;
    }

    /// <summary>Liest den Datenstrom ganz ein, höchstens <see cref="MaxBytes"/>.</summary>
    public static async Task<byte[]> ReadAllAsync(Stream input, CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + read > MaxBytes) throw new InvalidImageException($"Die Datei ist zu groß. Erlaubt sind höchstens {MaxBytes / 1024 / 1024} MB.") { TooLarge = true };
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Öffnet ein Bild (die Pixel dekodiert libvips erst beim Weiterverarbeiten, Fehler kommen dann als <see cref="VipsException"/>
    /// — deshalb alles in <see cref="RunAsync{T}"/> ausführen). <paramref name="animated"/>: bei GIF/WebP so viele Frames, wie das
    /// Pixel-Budget erlaubt, sonst nur der erste.
    /// </summary>
    public static Image Open(byte[] data, bool animated = false)
    {
        var kind = Detect(data) ?? throw new InvalidImageException("Kein Bild in einem erlaubten Format (JPG, PNG, GIF, WebP).");
        try
        {
            using var header = Load(kind, data, 1);
            // Mit einem Frame geladen ist die Höhe die eines Frames.
            var perFrame = (long)header.Width * header.Height;
            if (header.Width <= 0 || header.Height <= 0)
                throw new InvalidImageException("Das Bild hat keine Größe.");
            if (header.Width > MaxSide || header.Height > MaxSide || perFrame > MaxPixels)
                throw new InvalidImageException($"Das Bild hat zu viele Bildpunkte ({header.Width} × {header.Height}). Erlaubt sind höchstens "
                    + $"{MaxPixels / 1_000_000} Megapixel und {MaxSide} Pixel je Seite. Bitte verkleinere es.") { TooLarge = true };
            var pages = header.GetTypeOf("n-pages") != 0 ? Convert.ToInt32(header.Get("n-pages")) : 1;
            var frames = animated && pages > 1 ? (int)Math.Clamp(MaxPixels / perFrame, 1, Math.Min(pages, MaxFrames)) : 1;
            return Load(kind, data, frames);
        }
        catch (VipsException ex)
        {
            throw new InvalidImageException("Das Bild konnte nicht gelesen werden.", ex);
        }
    }

    private static Image Load(ImageKind kind, byte[] data, int frames) => kind switch
    {
        ImageKind.Jpeg => Image.JpegloadBuffer(data, failOn: Enums.FailOn.Error),
        ImageKind.Png => Image.PngloadBuffer(data, failOn: Enums.FailOn.Error),
        ImageKind.Gif => Image.GifloadBuffer(data, n: frames, failOn: Enums.FailOn.Error),
        _ => Image.WebploadBuffer(data, n: frames, failOn: Enums.FailOn.Error),
    };

    /// <summary>Prüft ein Bild vollständig (erster Frame wird dekodiert), ohne es zu verändern.</summary>
    public static Task<ImageKind> ValidateAsync(byte[] data, CancellationToken ct = default) => RunAsync(() =>
    {
        using var image = Open(data);
        image.Avg();
        return Detect(data)!.Value;
    }, ct);

    /// <summary>Führt Bildarbeit aus: höchstens zwei gleichzeitig, libvips-Fehler werden zu <see cref="InvalidImageException"/>.</summary>
    public static async Task<T> RunAsync<T>(Func<T> work, CancellationToken ct = default)
    {
        await Slots.WaitAsync(ct);
        try
        {
            return await Task.Run(work, ct);
        }
        catch (VipsException ex)
        {
            throw new InvalidImageException("Das Bild konnte nicht gelesen werden.", ex);
        }
        finally
        {
            Slots.Release();
        }
    }

    /// <summary>
    /// Verkleinert (nie vergrößert) auf höchstens <paramref name="maxWidth"/> × <paramref name="maxHeight"/> je Frame, Seitenverhältnis
    /// bleibt. Dreht vorher nach der EXIF-Ausrichtung. Gibt immer ein neues Bild zurück.
    /// </summary>
    public static Image Shrink(Image image, int maxWidth, int maxHeight)
    {
        var pages = Pages(image);
        var pageHeight = pages > 1 ? image.PageHeight : image.Height;
        using var upright = pages > 1 ? image.Copy() : image.Autorot();
        if (pages == 1) pageHeight = upright.Height;
        var scale = Math.Min(1.0, Math.Min(maxWidth / (double)upright.Width, maxHeight / (double)pageHeight));
        if (scale >= 1.0) return upright.Copy();

        var width = Math.Max(1, (int)Math.Round(upright.Width * scale));
        var newPageHeight = Math.Max(1, (int)Math.Round(pageHeight * scale));
        var hscale = width / (double)upright.Width;
        var vscale = newPageHeight / (double)pageHeight;

        Image resized;
        if (upright.HasAlpha())
        {
            // Mit vormultipliziertem Alpha skalieren, sonst entstehen dunkle Ränder an transparenten Kanten.
            using var pre = upright.Premultiply();
            using var scaled = pre.Resize(hscale, vscale: vscale);
            using var un = scaled.Unpremultiply();
            resized = un.Cast(upright.Format);
        }
        else
        {
            resized = upright.Resize(hscale, vscale: vscale);
        }
        if (pages <= 1) return resized;
        using (resized) return resized.Mutate(m => m.Set(GValue.GIntType, "page-height", newPageHeight));
    }

    /// <summary>
    /// Speichert im Format der Endung (.jpg/.jpeg, .webp, .gif, sonst PNG), Qualität 85. Metadaten (EXIF mit GPS, XMP, IPTC)
    /// werden entfernt, nur das Farbprofil bleibt. JPEG und PNG bekommen nur den ersten Frame, JPEG ohne Transparenz (weiß).
    /// </summary>
    public static byte[] Save(Image image, string ext)
    {
        ext = ext.ToLowerInvariant();
        const Enums.ForeignKeep keep = Enums.ForeignKeep.Icc;
        if (ext is ".webp") return image.WebpsaveBuffer(q: 85, keep: keep);
        if (ext is ".gif") return image.GifsaveBuffer(keep: keep);

        using var first = Pages(image) > 1 ? image.Crop(0, 0, image.Width, image.PageHeight) : image.Copy();
        if (ext is ".jpg" or ".jpeg")
        {
            using var flat = first.HasAlpha() ? first.Flatten(background: [255, 255, 255]) : first.Copy();
            return flat.JpegsaveBuffer(q: 85, keep: keep);
        }
        return first.PngsaveBuffer(keep: keep);
    }

    private static int Pages(Image image) =>
        image.PageHeight > 0 && image.PageHeight < image.Height && image.Height % image.PageHeight == 0 ? image.Height / image.PageHeight : 1;
}
