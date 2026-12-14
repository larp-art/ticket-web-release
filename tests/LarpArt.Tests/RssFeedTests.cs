using System.Xml.Linq;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// RSS-Feed der kommenden Veranstaltungen (GET /api/events/feed.rss): nur veröffentlichte, nicht geheime, nicht vergangene;
// gültiges RSS 2.0 mit sauber escapten Texten.
public class RssFeedTests
{
    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Event Ev(string slug, bool published = true, bool secret = false, int startInDays = 30) => new()
    {
        Id = Guid.NewGuid(), Title = slug, Slug = slug, IsPublished = published, IsSecret = secret,
        StartDate = DateTime.UtcNow.Date.AddDays(startInDays), EndDate = DateTime.UtcNow.Date.AddDays(startInDays + 2),
    };

    private static async Task<XDocument> FeedAsync(AppDbContext db)
    {
        var config = Substitute.For<IConfiguration>();
        config["Email:SiteUrl"].Returns("https://larp.example");
        var ctrl = new EventsController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), config, Substitute.For<LarpArt.Application.IPermissionService>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

        var result = Assert.IsType<FileContentResult>(await ctrl.GetRssFeed(default));
        Assert.Equal("application/rss+xml; charset=utf-8", result.ContentType);
        Assert.Contains("max-age", ctrl.Response.Headers.CacheControl.ToString());
        return XDocument.Load(new MemoryStream(result.FileContents));
    }

    [Fact]
    public async Task Feed_ContainsOnlyPublicUpcomingEvents()
    {
        using var db = CreateDb();
        db.Events.AddRange(
            Ev("kommend"),
            Ev("laeuft-gerade", startInDays: -1),
            Ev("entwurf", published: false),
            Ev("geheim", secret: true),
            Ev("vorbei", startInDays: -10));
        db.SaveChanges();

        var feed = await FeedAsync(db);

        var titles = feed.Descendants("item").Select(i => i.Element("title")!.Value).OrderBy(t => t).ToList();
        Assert.Equal(["kommend", "laeuft-gerade"], titles);
    }

    [Fact]
    public async Task Feed_IsValidRss_WithAbsoluteLinksAndStableGuid()
    {
        using var db = CreateDb();
        var ev = Ev("sommer-larp");
        ev.Title = "Ritter & <Drachen>";
        ev.Description = "<p>Ein <strong>großes</strong> Abenteuer &amp; mehr</p><script>alert(1)</script>";
        ev.Location = new Location { Id = Guid.NewGuid(), Name = "Burg Eltz", Address = "Wierschem" };
        db.Events.Add(ev);
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), SiteName = "Testorga" });
        db.SaveChanges();

        var feed = await FeedAsync(db);

        Assert.Equal("2.0", feed.Root!.Attribute("version")!.Value);
        var channel = feed.Root.Element("channel")!;
        Assert.Contains("Testorga", channel.Element("title")!.Value);
        var item = Assert.Single(channel.Elements("item"));
        Assert.Equal("Ritter & <Drachen>", item.Element("title")!.Value);
        Assert.Equal("https://larp.example/events/sommer-larp", item.Element("link")!.Value);
        Assert.Equal($"urn:uuid:{ev.Id}", item.Element("guid")!.Value);
        Assert.Equal("false", item.Element("guid")!.Attribute("isPermaLink")!.Value);
        Assert.True(DateTimeOffset.TryParse(item.Element("pubDate")!.Value, out _));
        var description = item.Element("description")!.Value;
        Assert.Contains("Burg Eltz", description);
        Assert.Contains("großes", description);
        Assert.DoesNotContain("<", description);
    }

    [Theory]
    [InlineData("<p>Hallo&nbsp;<b>Welt</b></p>", 300, "Hallo Welt")]
    [InlineData("eins zwei drei vier", 12, "eins zwei …")]
    [InlineData(null, 300, "")]
    public void PlainText_StripsTagsAndShortens(string? html, int max, string expected) =>
        Assert.Equal(expected, RssFeedWriter.PlainText(html, max));
}
