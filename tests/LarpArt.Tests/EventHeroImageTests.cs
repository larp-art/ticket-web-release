using LarpArt.Api.Controllers;
using Xunit;

namespace LarpArt.Tests;

// Titelbild einer Veranstaltung: nur eigene Pfade oder http(s)-Links werden gespeichert
public class EventHeroImageTests
{
    [Theory]
    [InlineData("/uploads/bild.jpg", "/uploads/bild.jpg")]
    [InlineData("  https://example.org/a.png ", "https://example.org/a.png")]
    [InlineData("HTTP://example.org/a.png", "HTTP://example.org/a.png")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("htt", null)]                      // halb getippt (automatisches Speichern)
    [InlineData("javascript:alert(1)", null)]
    [InlineData("data:image/svg+xml;base64,AAAA", null)]
    [InlineData("//fremd.example/a.png", null)]
    [InlineData("/\\fremd.example/a.png", null)]
    public void NormalizeHeroImageUrl(string? input, string? expected)
        => Assert.Equal(expected, EventsController.NormalizeHeroImageUrl(input));

    [Fact]
    public void NormalizeHeroImageUrl_TooLong_IsDropped()
        => Assert.Null(EventsController.NormalizeHeroImageUrl("/" + new string('a', 1000)));
}
