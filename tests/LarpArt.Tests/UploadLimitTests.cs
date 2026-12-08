using System.Text.Json;
using LarpArt.Api.Services;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace LarpArt.Tests;

// Zu große Uploads: Die Meldung nennt Größe und Grenze, statt „ungültiges Format“ oder einer allgemeinen 400.
public class UploadLimitTests
{
    private sealed class Limit(long? max) : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;
        public long? MaxRequestBodySize { get; set; } = max;
    }

    private static IActionResult? Response(long? size, long? max, bool feature = true)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentLength = size;
        if (feature) context.Features.Set<IHttpMaxRequestBodySizeFeature>(new Limit(max));
        return UploadTooLarge.Response(context);
    }

    [Theory]
    [InlineData(25_000_000, 20_000_000, "23,9", "19")]
    [InlineData(20_000_001, 20_000_000, "19,1", "19")]
    [InlineData(3_000_000, 2_000_000, "2,9", "1,9")]
    public void Too_large_request_names_size_and_limit(long size, long max, string sizeText, string maxText)
    {
        var result = Assert.IsType<ObjectResult>(Response(size, max));
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, result.StatusCode);
        Assert.Equal($"Die Datei ist zu groß ({sizeText} MB). Erlaubt sind höchstens {maxText} MB.",
            JsonSerializer.SerializeToElement(result.Value).GetProperty("error").GetString());
    }

    [Fact]
    public void Other_invalid_requests_keep_their_usual_answer()
    {
        Assert.Null(Response(20_000_000, 20_000_000));
        Assert.Null(Response(null, 20_000_000));
        Assert.Null(Response(25_000_000, null));
        Assert.Null(Response(25_000_000, null, feature: false));
    }

    [Theory]
    [InlineData(8000, 6000)]
    [InlineData(16_385, 10)]
    public async Task Too_many_pixels_are_named_with_the_limits(int width, int height)
    {
        using var image = NetVips.Image.Black(width, height);
        var ex = await Assert.ThrowsAsync<InvalidImageException>(() => ImageOptimizer.OptimizeAsync(new MemoryStream(image.PngsaveBuffer()), ".png"));
        Assert.True(ex.TooLarge);
        Assert.Contains($"{width} × {height}", ex.UserMessage);
        Assert.Contains("40 Megapixel und 16384 Pixel", ex.UserMessage);
    }

    [Fact]
    public async Task Broken_images_are_not_called_too_large()
    {
        var ex = await Assert.ThrowsAsync<InvalidImageException>(() => ImageOptimizer.OptimizeAsync(new MemoryStream("kein bild"u8.ToArray()), ".png"));
        Assert.False(ex.TooLarge);
        Assert.Contains("Erlaubt sind JPG, PNG, GIF und WebP", ex.UserMessage);
    }
}
