using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Anordnung der Dashboard-Kacheln: Prüfen beim Speichern, Lesen, Rechte.</summary>
public class DashboardLayoutTests
{
    static Dictionary<string, DashboardTilePosition> Pos(params (string Key, int X, int Y)[] p) =>
        p.ToDictionary(x => x.Key, x => new DashboardTilePosition(x.X, x.Y));

    [Fact]
    public void Gueltige_Anordnung_wird_bereinigt()
    {
        var (layout, error) = DashboardLayouts.Validate(new DashboardLayout(
            Pos(("events", 0, 0), ("addon:Webmail:kachel", 7, 3)),
            Pos(("events", 3, 0)),
            new() { ["events"] = new(" #A1B2C3 "), ["tickets"] = new(null), ["pages"] = new("") },
            "#FFFFFF"));
        Assert.Null(error);
        Assert.Equal(new DashboardTilePosition(7, 3), layout!.Wide!["addon:Webmail:kachel"]);
        Assert.Equal(new DashboardTilePosition(3, 0), layout.Narrow!["events"]);
        // Farben klein, Kacheln ohne Farbe fallen weg
        Assert.Equal("#a1b2c3", Assert.Single(layout.Tiles!).Value.Background);
        Assert.Equal("#ffffff", layout.Background);
    }

    [Fact]
    public void Leere_Anordnung_wird_als_null_gespeichert()
    {
        var (layout, error) = DashboardLayouts.Validate(new DashboardLayout([], [], [], " "));
        Assert.Null(error);
        Assert.Null(DashboardLayouts.Write(layout!));
        Assert.Null(DashboardLayouts.Write(DashboardLayouts.Validate(null).Layout!));
    }

    [Theory]
    [InlineData(8, 0, true)]    // nur 8 Spalten: 0–7
    [InlineData(-1, 0, true)]
    [InlineData(0, 40, true)]   // höchstens 40 Zeilen
    [InlineData(7, 39, false)]
    public void Platz_muss_im_breiten_Raster_liegen(int x, int y, bool fails) =>
        Assert.Equal(fails, DashboardLayouts.Validate(new DashboardLayout(Pos(("events", x, y)), null, null, null)).Error != null);

    [Fact]
    public void Handy_Raster_hat_vier_Spalten()
    {
        Assert.NotNull(DashboardLayouts.Validate(new DashboardLayout(null, Pos(("events", 4, 0)), null, null)).Error);
        Assert.Null(DashboardLayouts.Validate(new DashboardLayout(null, Pos(("events", 3, 0)), null, null)).Error);
    }

    [Fact]
    public void Zwei_Kacheln_auf_einem_Platz_sind_ein_Fehler() =>
        Assert.NotNull(DashboardLayouts.Validate(new DashboardLayout(Pos(("events", 1, 1), ("tickets", 1, 1)), null, null, null)).Error);

    [Theory]
    [InlineData("red")]
    [InlineData("#abc")]
    [InlineData("#12345g")]
    [InlineData("url(javascript:alert(1))")]
    [InlineData("#123456; background-image:url(x)")]
    public void Nur_Farben_als_rrggbb(string color)
    {
        Assert.NotNull(DashboardLayouts.Validate(new DashboardLayout(null, null, new() { ["events"] = new(color) }, null)).Error);
        Assert.NotNull(DashboardLayouts.Validate(new DashboardLayout(null, null, null, color)).Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<script>")]
    [InlineData("a b")]
    [InlineData(":addon")]
    public void Unbekannte_Schluessel_werden_abgelehnt(string key)
    {
        Assert.NotNull(DashboardLayouts.Validate(new DashboardLayout(Pos((key, 0, 0)), null, null, null)).Error);
        Assert.NotNull(DashboardLayouts.Validate(new DashboardLayout(null, null, new() { [key] = new("#000000") }, null)).Error);
    }

    [Fact]
    public void Zu_viele_Kacheln()
    {
        var many = Enumerable.Range(0, DashboardLayouts.MaxTiles + 1).ToDictionary(i => $"t{i}", i => new DashboardTileStyle("#000000"));
        Assert.NotNull(DashboardLayouts.Validate(new DashboardLayout(null, null, many, null)).Error);
    }

    [Fact]
    public void Unlesbares_ergibt_die_Vorgabe()
    {
        Assert.Same(DashboardLayouts.Empty, DashboardLayouts.Read("{ kaputt"));
        Assert.Same(DashboardLayouts.Empty, DashboardLayouts.Read(null));
    }

    [Fact]
    public async Task Endpunkte_speichern_und_lesen()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var controller = new DashboardLayoutController(db);

        Assert.IsType<BadRequestObjectResult>(await controller.Save(new DashboardLayout(null, null, null, "rot"), default));
        Assert.Null(db.SiteSettings.SingleOrDefault()?.DashboardLayoutJson);

        Assert.IsType<OkObjectResult>(await controller.Save(
            new DashboardLayout(Pos(("tickets", 2, 1)), null, new() { ["tickets"] = new("#336699") }, null), default));
        var read = Assert.IsType<DashboardLayout>(Assert.IsType<OkObjectResult>(await controller.Get(default)).Value);
        Assert.Equal(new DashboardTilePosition(2, 1), read.Wide!["tickets"]);
        Assert.Equal("#336699", read.Tiles!["tickets"].Background);

        // Leeres Objekt = zurück zur Vorgabe
        await controller.Save(new DashboardLayout(null, null, null, null), default);
        Assert.Null((await db.SiteSettings.SingleAsync()).DashboardLayoutJson);
    }

    [Fact]
    public void Lesen_mit_Dashboard_Recht_speichern_nur_Admin()
    {
        var get = typeof(DashboardLayoutController).GetMethod(nameof(DashboardLayoutController.Get))!;
        var save = typeof(DashboardLayoutController).GetMethod(nameof(DashboardLayoutController.Save))!;
        Assert.Equal("Dashboard", Assert.Single(get.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>()).Policy);
        Assert.Equal("Admin", Assert.Single(save.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>()).Roles);
    }
}
