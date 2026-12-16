using LarpArt.Api.Controllers;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Design → Titelleiste: nur "standard" und "stage" werden gespeichert, alles andere als null (= Standard).</summary>
public class DesignNavbarLayoutTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private async Task<DesignSettings> SaveAndLoad(DesignSettings request)
    {
        var controller = new DesignController(_db, new ConfigurationBuilder().Build(), new TestEnv());
        Assert.IsType<NoContentResult>(await controller.Update(request, default));
        var ok = Assert.IsType<OkObjectResult>(await controller.Get(default));
        return Assert.IsType<DesignSettings>(ok.Value);
    }

    [Theory]
    [InlineData("stage", "stage")]
    [InlineData("standard", "standard")]
    [InlineData(null, null)]
    [InlineData("Stage", null)]
    [InlineData("<script>", null)]
    public async Task Nur_bekannte_Werte_bleiben(string? sent, string? stored) =>
        Assert.Equal(stored, (await SaveAndLoad(new DesignSettings(NavbarLayout: sent))).NavbarLayout);

    [Fact]
    public async Task Logohoehe_bleibt_begrenzt_auch_im_Buehnen_Design() =>
        Assert.Equal(160, (await SaveAndLoad(new DesignSettings(NavbarLogoHeightPx: 400, NavbarLayout: "stage"))).NavbarLogoHeightPx);

    [Fact]
    public async Task Menuereihenfolge_behaelt_gueltige_Schluessel_ohne_Doppelte()
    {
        var page = Guid.NewGuid().ToString();
        var stored = (await SaveAndLoad(new DesignSettings(NavOrder:
            ["account", $"page:{page}", "addon:kartenwerkstatt:karten", "account", "<script>", "page:../x", "orga", "logout", "lang"]))).NavOrder;
        Assert.Equal(["account", $"page:{page}", "addon:kartenwerkstatt:karten", "orga", "logout", "lang"], stored);
    }

    [Fact]
    public async Task Logo_Stelle_bleibt_in_der_Menuereihenfolge() =>
        Assert.Equal(["admin", "logo", "account"], (await SaveAndLoad(new DesignSettings(NavOrder: ["admin", "logo", "account", "logo"]))).NavOrder);

    [Theory]
    [InlineData(4, 10)]
    [InlineData(18, 18)]
    [InlineData(60, 28)]
    public async Task Menue_Schriftgroesse_bleibt_begrenzt(int sent, int stored) =>
        Assert.Equal(stored, (await SaveAndLoad(new DesignSettings(NavFontSizePx: sent))).NavFontSizePx);

    [Fact]
    public async Task Leere_Menuereihenfolge_wird_null() =>
        Assert.Null((await SaveAndLoad(new DesignSettings(NavOrder: ["", "!!"]))).NavOrder);
}

file sealed class TestEnv : IWebHostEnvironment
{
    public string WebRootPath { get; set; } = Path.GetTempPath();
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ApplicationName { get; set; } = "Test";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = Path.GetTempPath();
    public string EnvironmentName { get; set; } = "Development";
}
