using System.Text;
using LarpArt.Infrastructure.Services;
using NetVips;
using Xunit;

namespace LarpArt.Tests;

// Bilder (libvips): nur JPEG/PNG/GIF/WebP werden gelesen, egal welche Endung; Grenzen für Größe und Animationen;
// Verkleinern, Drehen nach EXIF und Entfernen der Metadaten (GPS).
public class ImageDecodingTests
{
    private static Image Solid(int width, int height, int bands = 3) => Image.Black(width, height, bands: bands);

    private static byte[] Animated(int width, int frameHeight, int frames)
    {
        // Jeder Frame mit eigenem Grauwert, sonst fasst der WebP-Kodierer gleiche Frames zusammen.
        using var xy = Image.Xyz(width, frameHeight * frames);
        using var row = xy[1];
        using var index = (row / frameHeight).Floor();
        using var gray = (index * 37 % 256).Cast(Enums.BandFormat.Uchar);
        using var strip = gray.Bandjoin(gray, gray);
        using var anim = strip.Mutate(m =>
        {
            m.Set(GValue.GIntType, "page-height", frameHeight);
            m.Set(GValue.ArrayIntType, "delay", Enumerable.Repeat(100, frames).ToArray());
            m.Set(GValue.GIntType, "loop", 0);
        });
        return anim.WebpsaveBuffer(lossless: true);
    }

    private static async Task<Image> Optimize(byte[] input, string ext)
    {
        var (output, _) = await ImageOptimizer.OptimizeAsync(new MemoryStream(input), ext);
        using var ms = new MemoryStream();
        await output.CopyToAsync(ms);
        return Image.NewFromBuffer(ms.ToArray());
    }

    private static int Pages(Image image) => image.GetTypeOf("n-pages") != 0 ? Convert.ToInt32(image.Get("n-pages")) : 1;

    [Fact]
    public async Task Tiff_is_refused_even_with_an_image_extension()
    {
        using var image = Solid(4, 4);
        var tiff = image.TiffsaveBuffer();
        await Assert.ThrowsAsync<InvalidImageException>(() => ImageOptimizer.OptimizeAsync(new MemoryStream(tiff), ".jpg"));
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"/>")]
    [InlineData("%PDF-1.4\n1 0 obj << >> endobj\n%%EOF")]
    [InlineData("BM6\0\0\0\0\0\0\06\0\0\0(\0\0\0")]
    [InlineData("\0\0\0\u0018ftypheic\0\0\0\0mif1heic")]
    [InlineData("kein bild")]
    public async Task Other_formats_are_refused(string content)
    {
        var bytes = Encoding.Latin1.GetBytes(content);
        Assert.Null(ImageDecoding.Detect(bytes));
        await Assert.ThrowsAsync<InvalidImageException>(() => ImageOptimizer.OptimizeAsync(new MemoryStream(bytes), ".png"));
        await Assert.ThrowsAsync<InvalidImageException>(() => ImageDecoding.ValidateAsync(bytes));
    }

    [Fact]
    public void Other_libvips_loaders_are_blocked()
    {
        ImageDecoding.Detect([]); // Sperren setzen (statischer Konstruktor)
        using var image = Solid(4, 4);
        var tiff = image.TiffsaveBuffer();
        Assert.Throws<VipsException>(() => { using var t = Image.TiffloadBuffer(tiff); t.Avg(); });
        Assert.Throws<VipsException>(() => { using var s = Image.SvgloadBuffer(Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4\" height=\"4\"/>")); s.Avg(); });
    }

    [Fact]
    public async Task Allowed_formats_still_work()
    {
        using var image = Solid(4, 4);
        foreach (var (ext, bytes) in new[] { (".png", image.PngsaveBuffer()), (".jpg", image.JpegsaveBuffer()), (".webp", image.WebpsaveBuffer()) })
        {
            using var output = await Optimize(bytes, ext);
            Assert.Equal(4, output.Width);
        }
        Assert.Equal(ImageKind.Gif, await ImageDecoding.ValidateAsync(image.GifsaveBuffer()));
    }

    [Fact]
    public async Task Broken_image_is_refused()
    {
        using var image = Solid(64, 64);
        var jpeg = image.JpegsaveBuffer();
        await Assert.ThrowsAsync<InvalidImageException>(() => ImageOptimizer.OptimizeAsync(new MemoryStream(jpeg[..(jpeg.Length / 2)]), ".jpg"));
    }

    [Fact]
    public async Task Large_images_are_shrunk_to_1920()
    {
        using var image = Solid(4000, 1000);
        using var output = await Optimize(image.JpegsaveBuffer(), ".jpg");
        Assert.Equal((1920, 480), (output.Width, output.Height));
    }

    [Fact]
    public async Task Too_large_dimensions_are_refused_before_decoding()
    {
        using var wide = Solid(ImageDecoding.MaxSide + 1, 2);
        await Assert.ThrowsAsync<InvalidImageException>(() => ImageOptimizer.OptimizeAsync(new MemoryStream(wide.PngsaveBuffer()), ".png"));
        using var huge = Solid(7000, 6000, bands: 1); // 42 Mio. Pixel
        await Assert.ThrowsAsync<InvalidImageException>(() => ImageOptimizer.OptimizeAsync(new MemoryStream(huge.PngsaveBuffer()), ".png"));
    }

    [Fact]
    public async Task Long_animations_are_cut_to_the_frame_limit()
    {
        using var output = await Optimize(Animated(10, 10, 300), ".webp");
        Assert.Equal(ImageDecoding.MaxFrames, Pages(output));
    }

    [Fact]
    public async Task Animations_are_cut_to_the_pixel_budget()
    {
        using var output = await Optimize(Animated(1000, 1000, 45), ".webp");
        Assert.Equal(40, Pages(output)); // 40 Mio. Pixel / 1 Mio. je Frame
    }

    [Fact]
    public async Task Animated_webp_keeps_its_frames_when_shrunk()
    {
        using var output = await Optimize(Animated(3000, 1000, 3), ".webp");
        Assert.Equal(3, Pages(output));
        Assert.Equal((1920, 640), (output.Width, output.PageHeight));
    }

    [Fact]
    public async Task Orientation_is_applied_and_metadata_removed()
    {
        using var source = Solid(40, 20);
        using var tagged = source.Mutate(m =>
        {
            m.Set(GValue.GIntType, "orientation", 6); // 90° im Uhrzeigersinn
            m.Set(GValue.GStrType, "exif-ifd0-ImageDescription", "geheim (geheim, ASCII, 7 components, 7 bytes)");
            m.Set(GValue.GStrType, "exif-ifd3-GPSLatitudeRef", "N (N, ASCII, 2 components, 2 bytes)");
        });
        var jpeg = tagged.JpegsaveBuffer();
        using (var check = Image.NewFromBuffer(jpeg))
            Assert.NotEqual(IntPtr.Zero, check.GetTypeOf("exif-ifd3-GPSLatitudeRef"));

        using var output = await Optimize(jpeg, ".jpg");
        Assert.Equal((20, 40), (output.Width, output.Height));
        Assert.Equal(IntPtr.Zero, output.GetTypeOf("exif-data"));
        Assert.Equal(IntPtr.Zero, output.GetTypeOf("exif-ifd3-GPSLatitudeRef"));
        Assert.Equal(IntPtr.Zero, output.GetTypeOf("xmp-data"));
    }

    [Fact]
    public async Task Transparency_becomes_white_in_jpeg()
    {
        using var transparent = Solid(8, 8, bands: 4);
        using var output = await Optimize(transparent.PngsaveBuffer(), ".jpg");
        Assert.True(output.Avg() > 250);
    }
}
