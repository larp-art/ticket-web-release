using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Infobanner: Prüfen beim Speichern, Zeitraum, nur sichtbare für Besucher.</summary>
public class InfoBannersTests
{
    static readonly DateTimeOffset Jetzt = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    static InfoBanner Banner(string? title = "Hinweis", string? text = "Text", string? url = null, string? label = null,
        string? position = "footer", string? style = "info", bool permanent = true, DateTimeOffset? start = null, DateTimeOffset? end = null,
        bool active = true, string? id = null) =>
        new(id, active, title, text, url, label, position, style, permanent, start, end);

    static string? Fehler(InfoBanner b) => InfoBanners.Validate([b]).Error;

    [Fact]
    public void Gueltiges_Banner_wird_bereinigt_und_bekommt_eine_Kennung()
    {
        var (list, error) = InfoBanners.Validate([Banner(title: "  Neu‮ im\tShop ", text: "Zeile 1\r\n\n\n\nZeile 2\u0007 ", url: "https://beispiel.de/ab", label: " Mehr ")]);
        Assert.Null(error);
        var b = Assert.Single(list!);
        Assert.True(Guid.TryParse(b.Id, out _));
        Assert.Equal("Neu im Shop", b.Title);
        Assert.Equal("Zeile 1\n\nZeile 2", b.Text);
        Assert.Equal("https://beispiel.de/ab", b.LinkUrl);
        Assert.Equal("Mehr", b.LinkLabel);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("//fremd.example/x")]
    [InlineData("/\\fremd.example")]
    [InlineData("https://user:pw@beispiel.de")]
    [InlineData("ftp://beispiel.de")]
    [InlineData("beispiel.de")]
    [InlineData("https://beispiel.de/ x")]
    public void Unsichere_Links_werden_abgelehnt(string url) => Assert.NotNull(Fehler(Banner(url: url)));

    [Theory]
    [InlineData("/tickets")]
    [InlineData("/seite?x=1#teil")]
    [InlineData("https://beispiel.de/anmeldung")]
    [InlineData("http://beispiel.de")]
    public void Sichere_Links_gehen(string url) => Assert.Null(Fehler(Banner(url: url)));

    [Fact]
    public void Pflichtangaben_und_Grenzen()
    {
        Assert.NotNull(Fehler(Banner(title: " ", text: null)));                         // weder Titel noch Text
        Assert.Null(Fehler(Banner(title: null, text: "nur Text")));
        Assert.NotNull(Fehler(Banner(title: new string('a', InfoBanners.TitleMax + 1))));
        Assert.NotNull(Fehler(Banner(text: new string('a', InfoBanners.TextMax + 1))));
        Assert.NotNull(Fehler(Banner(label: "Mehr")));                                   // Linktext ohne Link
        Assert.NotNull(Fehler(Banner(position: "header")));
        Assert.NotNull(Fehler(Banner(style: "<b>")));
        Assert.NotNull(InfoBanners.Validate(Enumerable.Range(0, InfoBanners.MaxCount + 1).Select(_ => Banner()).ToList()).Error);
    }

    [Fact]
    public void Zeitraum_braucht_Beginn_vor_Ende()
    {
        Assert.NotNull(Fehler(Banner(permanent: false)));
        Assert.NotNull(Fehler(Banner(permanent: false, start: Jetzt)));
        Assert.NotNull(Fehler(Banner(permanent: false, start: Jetzt, end: Jetzt)));
        var (list, error) = InfoBanners.Validate([Banner(permanent: false, start: new DateTimeOffset(2026, 12, 24, 18, 0, 0, TimeSpan.FromHours(1)), end: Jetzt.AddDays(10))]);
        Assert.Null(error);
        Assert.Equal(TimeSpan.Zero, list![0].StartsAt!.Value.Offset);                     // in UTC gespeichert
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 17, 0, 0, TimeSpan.Zero), list[0].StartsAt);
        // Dauerhaft: Zeitraum wird verworfen
        Assert.Null(InfoBanners.Validate([Banner(start: Jetzt, end: Jetzt.AddDays(1))]).Banners![0].StartsAt);
    }

    [Fact]
    public void Doppelte_Kennung_bekommt_eine_neue()
    {
        var id = Guid.NewGuid().ToString();
        var list = InfoBanners.Validate([Banner(id: id), Banner(id: id), Banner(id: "<x>")]).Banners!;
        Assert.Equal(id, list[0].Id);
        Assert.Equal(3, list.Select(b => b.Id).Distinct().Count());
        Assert.All(list, b => Assert.True(Guid.TryParse(b.Id, out _)));
    }

    [Fact]
    public void Sichtbar_sind_nur_eingeschaltete_im_Zeitraum()
    {
        var banners = new[]
        {
            Banner(title: "immer"),
            Banner(title: "aus", active: false),
            Banner(title: "jetzt", permanent: false, start: Jetzt.AddHours(-1), end: Jetzt.AddHours(1)),
            Banner(title: "spaeter", permanent: false, start: Jetzt.AddHours(1), end: Jetzt.AddHours(2)),
            Banner(title: "vorbei", permanent: false, start: Jetzt.AddHours(-2), end: Jetzt),
        };
        var list = InfoBanners.Validate(banners).Banners!;
        Assert.Equal(["immer", "jetzt"], InfoBanners.Visible(list, Jetzt).Select(b => b.Title));
    }

    [Fact]
    public void Volle_Breite_und_Titelbanner_bleiben_erhalten()
    {
        var list = InfoBanners.Validate([Banner(position: "belowHeader") with { FullWidth = true }, Banner()]).Banners!;
        var sichtbar = InfoBanners.Visible(list, Jetzt);
        Assert.Equal([true, false], sichtbar.Select(b => b.FullWidth));
        Assert.Equal("belowHeader", sichtbar[0].Position);
        Assert.True(InfoBanners.Read(InfoBanners.Write(list))[0].FullWidth);
    }

    [Fact]
    public void Alte_Listen_ohne_volle_Breite_gelten_als_Kasten()
    {
        const string alt = "[{\"id\":\"7d0c2a1e-1111-4222-8333-444455556666\",\"isActive\":true,\"title\":\"Alt\",\"position\":\"footer\",\"style\":\"info\",\"permanent\":true}]";
        Assert.False(Assert.Single(InfoBanners.Read(alt)).FullWidth);
    }

    [Fact]
    public void Kaputtes_JSON_ergibt_keine_Banner() => Assert.Empty(InfoBanners.Read("{kaputt"));

    [Fact]
    public async Task Endpunkte_speichern_und_geben_Besuchern_nur_Sichtbares()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var controller = new InfoBannersController(db, new FesteUhr(Jetzt));

        Assert.IsType<BadRequestObjectResult>(await controller.Save([Banner(url: "javascript:alert(1)")], default));
        Assert.Null(db.SiteSettings.SingleOrDefault()?.InfoBannersJson);

        Assert.IsType<OkObjectResult>(await controller.Save(
            [Banner(title: "Sommerfest", permanent: false, start: Jetzt.AddDays(-1), end: Jetzt.AddDays(1), position: "aboveFooter", style: "notice"),
             Banner(title: "Altes", permanent: false, start: Jetzt.AddDays(-9), end: Jetzt.AddDays(-8))], default));

        var json = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await controller.GetVisible(default)).Value, JsonSerializerOptions.Web);
        var b = Assert.Single(json.EnumerateArray());
        Assert.Equal("Sommerfest", b.GetProperty("title").GetString());
        Assert.Equal("aboveFooter", b.GetProperty("position").GetString());
        Assert.False(b.TryGetProperty("startsAt", out _));                                  // Zeitraum bleibt intern

        var all = Assert.IsType<List<InfoBanner>>(Assert.IsType<OkObjectResult>(await controller.GetAll(default)).Value);
        Assert.Equal(2, all.Count);

        // Leere Liste löscht alles
        Assert.IsType<OkObjectResult>(await controller.Save([], default));
        Assert.Null(db.SiteSettings.Single().InfoBannersJson);
    }
}

sealed class FesteUhr(DateTimeOffset jetzt) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => jetzt;
}
