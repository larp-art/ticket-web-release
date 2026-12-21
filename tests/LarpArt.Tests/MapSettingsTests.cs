using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Kartendienste (Einstellungen → Location): Vorgabe wie vor der Einstellung, abgeschaltete Dienste werden nicht
/// eingebettet, alles aus bleibt aus.</summary>
public class MapSettingsTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private SettingsController Controller() => new(db, Substitute.For<LarpArt.Application.Interfaces.IEmailConfigService>(),
        Substitute.For<LarpArt.Application.Interfaces.IFeatureFlagService>(), new ConfigurationBuilder().Build(),
        Substitute.For<IWebHostEnvironment>(), Substitute.For<IDataProtectionProvider>())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test")) },
        },
    };

    private async Task<MapSettings> ReadAsync() =>
        Assert.IsType<MapSettings>(Assert.IsType<OkObjectResult>(await Controller().GetMapSettings(CancellationToken.None)).Value);

    [Fact]
    public void Never_saved_means_the_behaviour_before_the_setting()
    {
        var s = MapSettings.Parse(null);
        Assert.True(s.Google);
        Assert.True(s.What3Words);
        Assert.False(s.OpenStreetMap);
        Assert.False(s.Here);
        Assert.Equal(MapSettings.EmbedGoogle, s.Embed);
        Assert.False(s.EmbedOnClick);
    }

    [Fact]
    public void Broken_json_falls_back_to_the_default()
    {
        var s = MapSettings.Parse("{ kaputt");
        Assert.True(s.Google);
        Assert.Equal(MapSettings.EmbedGoogle, s.Embed);
    }

    [Theory]
    [InlineData(true, false, "google", "google")]
    [InlineData(false, true, "google", "none")]     // Google abgeschaltet: keine Google-Karte mehr
    [InlineData(false, true, "osm", "osm")]
    [InlineData(true, false, "osm", "none")]        // OpenStreetMap abgeschaltet
    [InlineData(true, true, "here", "none")]        // HERE WeGo lässt sich nicht einbetten
    [InlineData(true, true, "OSM ", "osm")]
    [InlineData(true, true, null, "none")]
    public void Only_an_enabled_service_can_be_embedded(bool google, bool osm, string? embed, string expected)
    {
        var s = new MapSettings { Google = google, OpenStreetMap = osm, Embed = embed! }.Normalize();
        Assert.Equal(expected, s.Embed);
    }

    [Fact]
    public async Task Without_saved_settings_the_public_answer_is_the_default()
    {
        var s = await ReadAsync();
        Assert.True(s.Google);
        Assert.Equal(MapSettings.EmbedGoogle, s.Embed);
    }

    [Fact]
    public async Task Everything_off_is_stored_and_stays_off()
    {
        var result = await Controller().UpdateMapSettings(
            new MapSettings { Google = false, OpenStreetMap = false, Here = false, What3Words = false, Embed = "google", EmbedOnClick = true }, CancellationToken.None);
        Assert.IsType<NoContentResult>(result);

        var s = await ReadAsync();
        Assert.False(s.Google);
        Assert.False(s.OpenStreetMap);
        Assert.False(s.Here);
        Assert.False(s.What3Words);
        Assert.Equal(MapSettings.EmbedNone, s.Embed);
        Assert.True(s.EmbedOnClick);
    }

    [Fact]
    public async Task Chosen_services_survive_saving_and_use_the_names_the_frontend_reads()
    {
        await Controller().UpdateMapSettings(
            new MapSettings { Google = false, OpenStreetMap = true, Here = true, What3Words = false, Embed = "osm", EmbedOnClick = true }, CancellationToken.None);

        var stored = (await db.SiteSettings.SingleAsync()).MapSettingsJson!;
        using var doc = JsonDocument.Parse(stored);
        Assert.False(doc.RootElement.GetProperty("google").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("openStreetMap").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("here").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("what3Words").GetBoolean());
        Assert.Equal("osm", doc.RootElement.GetProperty("embed").GetString());
        Assert.True(doc.RootElement.GetProperty("embedOnClick").GetBoolean());

        var s = await ReadAsync();
        Assert.True(s.OpenStreetMap);
        Assert.Equal(MapSettings.EmbedOpenStreetMap, s.Embed);
    }

    [Fact]
    public void Saving_needs_the_admin_role_reading_does_not()
    {
        var put = typeof(SettingsController).GetMethod(nameof(SettingsController.UpdateMapSettings))!;
        var auth = Assert.Single(put.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false));
        Assert.Equal("Admin", ((Microsoft.AspNetCore.Authorization.AuthorizeAttribute)auth).Roles);
        var get = typeof(SettingsController).GetMethod(nameof(SettingsController.GetMapSettings))!;
        Assert.Empty(get.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false));
    }

    [Fact]
    public void The_nginx_policy_allows_the_embeddable_services()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "nginx", "nginx.conf.template"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var csp = File.ReadAllLines(Path.Combine(dir!, "nginx", "nginx.conf.template")).Where(l => l.TrimStart().StartsWith("add_header Content-Security-Policy") && l.Contains("frame-src")).ToList();
        Assert.Equal(3, csp.Count);   // Server, Oberfläche (location / mit den eingestellten Einbettern) und /api/; Uploads betten nichts ein
        Assert.All(csp, line =>
        {
            var frameSrc = line[line.IndexOf("frame-src", StringComparison.Ordinal)..];
            frameSrc = frameSrc[..frameSrc.IndexOf(';')];
            Assert.Contains("https://www.openstreetmap.org", frameSrc);
            Assert.Contains("https://www.google.com", frameSrc);
            Assert.DoesNotContain("here.com", frameSrc);   // HERE WeGo verbietet das Einbetten, bleibt Link
        });
    }
}
