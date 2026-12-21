using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Linkvorschau: Kopf der index.html je Seite (MetaController, per SSI im Frontend-nginx eingesetzt)
public class PageMetaTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private MetaController Controller(string? originalUri = null)
    {
        var r2 = Substitute.For<IR2StorageService>();
        r2.GetPublicUrl(Arg.Any<string>()).Returns(c => "https://bilder.example/" + c.Arg<string>());
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Email:SiteUrl"] = "https://orga.example" }).Build();
        var ctx = new DefaultHttpContext();
        if (originalUri != null) ctx.Request.Headers["X-Original-URI"] = originalUri;
        return new MetaController(db, r2, config) { ControllerContext = new ControllerContext { HttpContext = ctx } };
    }

    private async Task<string> HeadAsync(string? path, string? originalUri = null) =>
        (await Controller(originalUri).Head(path, default)).Content!;

    private async Task SeedAsync()
    {
        db.SiteSettings.Add(new SiteSettings { SiteName = "Ork-Larp" });
        db.Pages.Add(new Page
        {
            Id = Guid.NewGuid(), Slug = "was-ist-ork-larp", Title = "Was ist Ork-Larp?", IsPublished = true,
            Content = """[{"id":"a","type":"image","url":"/uploads/ork.jpg","alt":""},{"id":"b","type":"richtext","content":"<p>Wir haben einen <b>Entwurf</b> &amp; mehr.</p>"}]""",
        });
        db.Pages.Add(new Page { Id = Guid.NewGuid(), Slug = "geheim", Title = "Entwurf", IsPublished = false, Content = "<p>intern</p>" });
        db.Pages.Add(new Page { Id = Guid.NewGuid(), Slug = "start", Title = "Start", PageClass = PageClass.Home, IsPublished = true, Content = "<p>Willkommen im Lager.</p>" });
        db.Events.Add(new Event { Id = Guid.NewGuid(), Slug = "sommer", Title = "Sommerlager", Subtitle = "Drei Tage im Wald", IsPublished = true, HeroImageUrl = "https://cdn.example/s.jpg" });
        db.Events.Add(new Event { Id = Guid.NewGuid(), Slug = "noch-nicht", Title = "Geheimes Event", IsPublished = false });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Seite_mit_Titel_Text_und_Bild()
    {
        await SeedAsync();
        var head = await HeadAsync(null, originalUri: "/was-ist-ork-larp?utm_source=x");
        Assert.Contains("<title>Was ist Ork-Larp? – Ork-Larp</title>", head);
        Assert.Contains("""<meta property="og:title" content="Was ist Ork-Larp?" />""", head);
        Assert.Contains("""<meta property="og:site_name" content="Ork-Larp" />""", head);
        Assert.Contains("""<meta property="og:description" content="Wir haben einen Entwurf &amp; mehr." />""", head);
        Assert.Contains("""<meta property="og:image" content="https://orga.example/uploads/ork.jpg" />""", head);
        Assert.Contains("""<meta property="og:url" content="https://orga.example/was-ist-ork-larp" />""", head);
        Assert.Contains("summary_large_image", head);
    }

    [Fact]
    public async Task Galerie_mit_Passwort_ohne_Vorschaubild()
    {
        await SeedAsync();
        var offen = new Gallery { Id = Guid.NewGuid(), Slug = "sommer-2026", Title = "Sommer 2026", IsPublished = true, CoverImageKey = "s/1.jpg" };
        var gesperrt = new Gallery { Id = Guid.NewGuid(), Slug = "intern", Title = "Intern", IsPublished = true, CoverImageKey = "i/1.jpg" };
        LarpArt.Api.Services.GalleryAccess.SetPassword(gesperrt, "geheim1");
        var privat = new Gallery { Id = Guid.NewGuid(), Slug = "privat", Title = "Privat", IsPublished = true, CoverImageKey = "p/1.jpg", PrivateImages = true };
        db.Galleries.AddRange(offen, gesperrt, privat);
        await db.SaveChangesAsync();

        Assert.Contains("https://bilder.example/s/1.jpg", await HeadAsync("/galerien/sommer-2026"));
        var head = await HeadAsync("/galerien/intern");
        Assert.Contains("<title>Intern – Ork-Larp</title>", head);
        Assert.DoesNotContain("og:image", head);
        Assert.DoesNotContain("og:image", await HeadAsync("/galerien/privat"));
    }

    [Fact]
    public async Task Startseite_und_Veranstaltung()
    {
        await SeedAsync();
        var home = await HeadAsync("/");
        Assert.Contains("<title>Ork-Larp</title>", home);
        Assert.Contains("Willkommen im Lager.", home);

        var ev = await HeadAsync("/events/sommer/register");
        Assert.Contains("<title>Sommerlager – Ork-Larp</title>", ev);
        Assert.Contains("Drei Tage im Wald", ev);
        Assert.Contains("https://cdn.example/s.jpg", ev);
        Assert.Contains("<title>Sommerlager – Ork-Larp</title>", await HeadAsync("/embed/events/sommer"));
    }

    [Theory]
    [InlineData("/geheim")]
    [InlineData("/events/noch-nicht")]
    [InlineData("/admin/users")]
    [InlineData("/gibt-es-nicht")]
    public async Task Nicht_oeffentliches_verraet_nichts(string path)
    {
        await SeedAsync();
        var head = await HeadAsync(path);
        Assert.Contains("<title>Ork-Larp</title>", head);
        Assert.DoesNotContain("Entwurf", head);
        Assert.DoesNotContain("Geheim", head);
        Assert.DoesNotContain("og:description", head);
    }

    [Fact]
    public async Task Ohne_Einstellungen_der_Standardname()
    {
        Assert.Contains($"<title>{MetaController.DefaultSiteName}</title>", await HeadAsync("/"));
    }

    [Fact]
    public void Ausgabe_ist_maskiert()
    {
        var html = PageMetaHtml.Render(new PageMeta("A \"B\" <C>", "<script>alert(1)</script>", "x\" onload=\"y", null, "https://o.example/"));
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("\" onload=\"", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Theory]
    [InlineData("/uploads/a.jpg", "https://o.example/uploads/a.jpg")]
    [InlineData("https://cdn.example/a.jpg", "https://cdn.example/a.jpg")]
    [InlineData("//evil.example/a.jpg", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("data:image/png;base64,AAA", null)]
    [InlineData("", null)]
    public void Bildadressen_absolut_oder_gar_nicht(string input, string? expected) =>
        Assert.Equal(expected, PageMetaHtml.Absolute(input, "https://o.example"));

    [Fact]
    public void Text_wird_am_Wortende_gekuerzt()
    {
        var text = PageMetaHtml.TextFromHtml("<p>" + string.Join(' ', Enumerable.Repeat("Ork", 100)) + "</p>")!;
        Assert.True(text.Length <= PageMetaHtml.DescriptionLength + 2);
        Assert.EndsWith("Ork …", text);
        Assert.Equal("Eins Zwei", PageMetaHtml.TextFromHtml("<p>Eins</p><p>Zwei</p>"));
        Assert.Equal("Alt", PageMetaHtml.TextFromBlocks("<p>Alt</p>"));   // älteres Format ohne Bausteine
        Assert.Null(PageMetaHtml.TextFromBlocks("[]"));
    }

    [Theory]
    [InlineData("/a/b?x=1#y", new[] { "a", "b" })]
    [InlineData("/%C3%BCber-uns/", new[] { "über-uns" })]
    [InlineData("", new string[0])]
    public void Pfad_wird_zerlegt(string input, string[] expected) => Assert.Equal(expected, MetaController.Segments(input));
}
