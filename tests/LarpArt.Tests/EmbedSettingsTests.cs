using System.Text.Json;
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

// Einbinden per iframe (Konfiguration → Webseite): Die Adressen landen in einem Antwort-Header des internen nginx
// (CSP frame-ancestors). Deshalb gilt nur die enge Schreibweise https://Domain, alles andere wird abgelehnt.
public class EmbedSettingsTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private SettingsController Controller() => new(db, Substitute.For<IEmailConfigService>(), Substitute.For<IFeatureFlagService>(),
        Substitute.For<IConfiguration>(), Substitute.For<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(),
        Substitute.For<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>())
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    private async Task<string?> HeaderAsync()
    {
        var ctrl = Controller();
        Assert.IsType<NoContentResult>(await ctrl.GetFrameAncestors(default));
        return ctrl.Response.Headers.TryGetValue("X-Frame-Ancestors", out var value) ? value.ToString() : null;
    }

    [Theory]
    [InlineData("https://www.orga.example", "https://www.orga.example")]
    [InlineData("  HTTPS://WWW.Orga.Example/  ", "https://www.orga.example")]
    [InlineData("https://www.orga.example/veranstaltungen?x=1#oben", "https://www.orga.example")]
    [InlineData("https://*.orga.example", "https://*.orga.example")]
    [InlineData("https://orga.example:8443", "https://orga.example:8443")]
    [InlineData("https://xn--mller-kva.example", "https://xn--mller-kva.example")]
    public void Valid_addresses_are_normalised(string input, string expected) => Assert.Equal(expected, EmbedOrigins.Normalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("https://*")]
    [InlineData("http://www.orga.example")]              // nur https
    [InlineData("www.orga.example")]
    [InlineData("https://localhost")]
    [InlineData("https://192.168.1.5")]
    [InlineData("https://orga.example; script-src *")]   // Header-Injektion
    [InlineData("https://orga.example'unsafe-inline'")]
    [InlineData("https://orga.example\r\nSet-Cookie: a=b")]
    [InlineData("https://orga.example https://b.example")]
    [InlineData("https://*.*.example")]
    [InlineData("https://-orga.example")]
    [InlineData("https://müller.example")]
    [InlineData("'self'")]
    [InlineData("data:")]
    public void Anything_else_is_refused(string input) => Assert.Null(EmbedOrigins.Normalize(input));

    [Fact]
    public async Task Saved_addresses_come_back_and_reach_the_header()
    {
        var saved = await Controller().UpdateEmbedSettings(
            new EmbedSettingsRequest(["https://WWW.orga.example/", " ", "https://*.partner.example", "https://www.orga.example"]), default);

        var origins = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(saved).Value).GetProperty("origins")
            .EnumerateArray().Select(o => o.GetString()).ToList();
        Assert.Equal(["https://www.orga.example", "https://*.partner.example"], origins);
        Assert.Equal("https://www.orga.example https://*.partner.example", db.SiteSettings.Single().EmbedFrameAncestors);
        Assert.Equal("https://www.orga.example https://*.partner.example", await HeaderAsync());
    }

    [Fact]
    public async Task An_invalid_address_saves_nothing()
    {
        await Controller().UpdateEmbedSettings(new EmbedSettingsRequest(["https://www.orga.example"]), default);

        var result = await Controller().UpdateEmbedSettings(new EmbedSettingsRequest(["https://b.example", "https://x.example; default-src *"]), default);

        var body = JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.Equal("invalidOrigin", body.GetProperty("code").GetString());
        Assert.Equal("https://www.orga.example", db.SiteSettings.AsNoTracking().Single().EmbedFrameAncestors);
    }

    [Fact]
    public async Task An_empty_list_removes_the_header()
    {
        await Controller().UpdateEmbedSettings(new EmbedSettingsRequest(["https://www.orga.example"]), default);
        await Controller().UpdateEmbedSettings(new EmbedSettingsRequest([]), default);

        Assert.Null(db.SiteSettings.AsNoTracking().Single().EmbedFrameAncestors);
        Assert.Null(await HeaderAsync());
    }

    [Fact]
    public async Task Without_settings_there_is_no_header() => Assert.Null(await HeaderAsync());

    // Steht doch einmal etwas Fremdes in der Datenbank (von Hand geändert), kommt es nicht in den Header
    [Fact]
    public async Task Tampered_database_values_never_reach_the_header()
    {
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), EmbedFrameAncestors = "https://ok.example *; script-src * https://x.example;" });
        await db.SaveChangesAsync();

        Assert.Equal("https://ok.example", await HeaderAsync());
    }

    [Fact]
    public async Task More_than_twenty_addresses_are_refused()
    {
        var many = Enumerable.Range(1, EmbedOrigins.MaxEntries + 1).Select(i => $"https://s{i}.example").ToList();
        var result = await Controller().UpdateEmbedSettings(new EmbedSettingsRequest(many), default);
        Assert.Equal("tooMany", JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(result).Value).GetProperty("code").GetString());
    }
}
