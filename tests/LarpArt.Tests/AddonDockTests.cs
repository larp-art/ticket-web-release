using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Plugins;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Andockpunkte der Addons: addon.json einlesen, Standard-Anzeige, Ein-/Ausschalten (siehe AddonManifest.cs).</summary>
public class AddonDockTests
{
    const string KartenwerkstattJson = """
        {
          "key": "Kartenwerkstatt",
          "displayName": { "de": "Kartenwerkstatt", "en": "Map workshop" },
          "version": "1.1.0",
          "icon": "🗺️",
          "app": "/api/kartenwerkstatt/app/",
          "dock": [
            { "id": "menu", "type": "menu", "slots": ["admin.unbekannt", "admin.settings.locations", "admin.settings"], "label": "Kartenwerkstatt" },
            { "id": "kachel", "type": "tile", "label": { "de": "Kartenwerkstatt", "en": "Map workshop" }, "default": false }
          ]
        }
        """;

    [Fact]
    public void Parse_nimmt_erste_bekannte_Stelle_und_app_als_Pfad()
    {
        var warnings = new List<string>();
        var m = AddonDocks.Parse(KartenwerkstattJson, "Kartenwerkstatt", warnings)!;
        Assert.Empty(warnings);
        Assert.True(m.FromFile);
        Assert.Equal("Map workshop", m.DisplayName!.En);
        var menu = m.Dock.Single(i => i.Id == "menu");
        Assert.Equal(AddonSlots.AdminSettingsLocations, menu.Slot);
        Assert.Equal("/api/kartenwerkstatt/app/", menu.Path);
        Assert.True(menu.DefaultEnabled);
        var tile = m.Dock.Single(i => i.Id == "kachel");
        Assert.Equal(AddonSlots.AdminDashboard, tile.Slot);
        Assert.False(tile.DefaultEnabled);
        Assert.Equal("🗺️", m.Icon);
    }

    [Fact]
    public void Parse_lehnt_fremden_Key_ab()
    {
        var warnings = new List<string>();
        Assert.Null(AddonDocks.Parse(KartenwerkstattJson, "Shop", warnings));
        Assert.Contains(warnings, w => w.Contains("Kartenwerkstatt"));
    }

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("https://evil.example/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/a b")]
    [InlineData("/\\evil")]
    [InlineData("relativ/pfad")]
    public void Parse_verwirft_fremde_oder_ungueltige_Pfade(string path)
    {
        var json = JsonSerializer.Serialize(new { dock = new[] { new { id = "x", type = "menu", slot = "admin.nav", label = "X", path } } });
        var warnings = new List<string>();
        var m = AddonDocks.Parse(json, "Test", warnings)!;
        Assert.Empty(m.Dock);
        Assert.NotEmpty(warnings);
    }

    [Fact]
    public void Parse_verwirft_doppelte_und_ungueltige_Eintraege_einzeln()
    {
        const string json = """
            { "dock": [
              { "id": "a", "type": "menu", "slot": "admin.nav", "label": "A", "path": "/a" },
              { "id": "a", "type": "menu", "slot": "admin.nav", "label": "A2", "path": "/a2" },
              { "id": "B!", "type": "menu", "slot": "admin.nav", "label": "B", "path": "/b" },
              { "id": "c", "type": "popup", "label": "C", "path": "/c" },
              { "id": "d", "type": "menu", "slot": "admin.gibtsnicht", "label": "D", "path": "/d" }
            ] }
            """;
        var warnings = new List<string>();
        var m = AddonDocks.Parse(json, "Test", warnings)!;
        Assert.Equal(["a", "d"], m.Dock.Select(i => i.Id));
        Assert.Equal("A", m.Dock[0].Label.De);
        Assert.Null(m.Dock[1].Slot);            // kein passender Platz in diesem Host: bleibt in der Liste, erscheint aber nirgends
        Assert.Equal(3, warnings.Count);
    }

    [Fact]
    public void Parse_kaputtes_JSON_ergibt_null_statt_Ausnahme()
    {
        var warnings = new List<string>();
        Assert.Null(AddonDocks.Parse("{ kaputt", "Test", warnings));
        Assert.Single(warnings);
    }

    [Fact]
    public void Legacy_entspricht_der_bisherigen_festen_Anzeige()
    {
        Assert.Equal(AddonSlots.AdminNav, AddonDocks.Legacy("Shop", "Shop", "/api/shop/admin-widget").Dock.Single().Slot);
        Assert.Equal("/api/slot-machine/app/", AddonDocks.Legacy("SlotMachine", "Bandit", "/w").Dock.Single().Path);
        Assert.Equal("/admin/postfach", AddonDocks.Legacy("Webmail", "Webmailer", "/w").Dock.Single().Path);
        Assert.Equal("/admin/addons/plugins/Neu", AddonDocks.Legacy("Neu", "Neu", "/w").Dock.Single().Path);
        Assert.Empty(AddonDocks.Legacy("OhneOberflaeche", "X", null).Dock);
    }

    // ── Controller ─────────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class FakeModule(string key, string? widget) : IPluginModule
    {
        public string Key => key;
        public string DisplayName => key;
        public string? AdminWidgetPath => widget;
        public void ConfigureServices(IServiceCollection services, IConfiguration configuration) { }
        public Task MigrateAsync(IServiceProvider services, CancellationToken ct = default) => Task.CompletedTask;
    }

    static (AddonDockController, AppDbContext) Create(params string[] roles)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var kw = new LoadedPlugin(new FakeModule("Kartenwerkstatt", "/api/kartenwerkstatt/admin/widget"), typeof(AddonDockTests).Assembly,
            AddonDocks.Parse(KartenwerkstattJson, "Kartenwerkstatt", []));
        var bandit = new LoadedPlugin(new FakeModule("SlotMachine", "/api/slot-machine/admin/widget"), typeof(AddonDockTests).Assembly);
        var c = new AddonDockController([kw, bandit], db);
        var identity = new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)), "test");
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
        return (c, db);
    }

    static List<AddonDockItemDto> Items(IActionResult r) => ((IEnumerable<AddonDockItemDto>)((OkObjectResult)r).Value!).ToList();

    static AddonDockChoiceDto Choice(string? display, params string[] slots) => new(slots.ToList(), display);

    [Fact]
    public async Task Dock_zeigt_Vorgaben_und_respektiert_gewaehlte_Stellen()
    {
        var (c, db) = Create("Admin");
        var items = Items(await c.GetDock(default));
        Assert.Equal(["Kartenwerkstatt:menu@admin.settings.locations", "SlotMachine:kachel@admin.dashboard"],
            items.Select(i => $"{i.Addon}:{i.Id}@{i.Slot}"));
        Assert.All(items, i => Assert.Equal(AddonDisplay.Page, i.Display));

        // Menüeintrag zusätzlich in die oberste Leiste und auf die Webseite, eingebettet; Kachel (von Haus aus aus) aufs Orga-Dashboard
        Assert.IsType<NoContentResult>(await c.SaveDock(new()
        {
            ["Kartenwerkstatt:menu"] = Choice(AddonDisplay.Embedded, "site.nav", "admin.settings.locations", "admin.nav"),
            ["Kartenwerkstatt:kachel"] = Choice(null, "orga.dashboard"),
            ["SlotMachine:kachel"] = Choice(null),
        }, default));
        items = Items(await c.GetDock(default));
        Assert.Equal(["Kartenwerkstatt:menu@admin.nav", "Kartenwerkstatt:menu@admin.settings.locations", "Kartenwerkstatt:menu@site.nav",
            "Kartenwerkstatt:kachel@orga.dashboard"], items.Select(i => $"{i.Addon}:{i.Id}@{i.Slot}"));
        Assert.Equal(AddonDisplay.Embedded, items[0].Display);
        Assert.Equal(AddonDisplay.Page, items[3].Display);
        Assert.Equal("🗺️", items[3].Icon);   // Kachel ohne eigenes Icon: Icon des Addons
    }

    [Fact]
    public async Task Speichern_laesst_Werte_anderer_Addons_stehen_und_speichert_nur_Abweichungen()
    {
        var (c, db) = Create("Admin");
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), AddonDockJson = """{"Entfernt:menu":false}""" });
        await db.SaveChangesAsync();

        await c.SaveDock(new()
        {
            ["SlotMachine:kachel"] = Choice(null),                                       // ausblenden: Abweichung
            ["Kartenwerkstatt:menu"] = Choice(AddonDisplay.Page, "admin.settings.locations"), // genau die Vorgabe
        }, default);
        var saved = JsonDocument.Parse((await db.SiteSettings.SingleAsync()).AddonDockJson!).RootElement;
        Assert.Equal(["Entfernt:menu", "SlotMachine:kachel"], saved.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(JsonValueKind.False, saved.GetProperty("Entfernt:menu").ValueKind);
        Assert.Equal(0, saved.GetProperty("SlotMachine:kachel").GetProperty("slots").GetArrayLength());

        // null = zurück zur Vorgabe
        await c.SaveDock(new() { ["SlotMachine:kachel"] = null }, default);
        Assert.Equal("""{"Entfernt:menu":false}""", (await db.SiteSettings.SingleAsync()).AddonDockJson);

        Assert.IsType<BadRequestObjectResult>(await c.SaveDock(new() { ["Shop:menu"] = Choice(null) }, default));
        Assert.IsType<BadRequestObjectResult>(await c.SaveDock(new() { ["SlotMachine:kachel"] = Choice(null, "admin.gibtsnicht") }, default));
        Assert.IsType<BadRequestObjectResult>(await c.SaveDock(new() { ["SlotMachine:kachel"] = Choice("popup", "admin.nav") }, default));
    }

    [Fact]
    public async Task Nur_Darstellung_aendern_behaelt_die_Stellen()
    {
        var (c, _) = Create("Admin");
        await c.SaveDock(new() { ["SlotMachine:kachel"] = new AddonDockChoiceDto(null, AddonDisplay.Embedded) }, default);
        var item = Items(await c.GetDock(default)).Single(i => i.Addon == "SlotMachine");
        Assert.Equal((AddonSlots.AdminDashboard, AddonDisplay.Embedded), (item.Slot, item.Display));
    }

    [Fact]
    public async Task Eintraege_mit_Rollen_gelten_auch_fuer_eingeschraenkte_Rollen()
    {
        const string json = """{ "key": "Kasse", "dock": [ { "id": "kachel", "type": "tile", "label": "Kasse", "path": "/kasse", "roles": ["Kassenwart"] } ] }""";
        var kasse = new LoadedPlugin(new FakeModule("Kasse", null), typeof(AddonDockTests).Assembly, AddonDocks.Parse(json, "Kasse", []));
        async Task<int> CountFor(params Claim[] claims)
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var c = new AddonDockController([kasse], db);
            c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } };
            return Items(await c.GetDock(default)).Count;
        }

        Assert.Equal(1, await CountFor(new Claim(ClaimTypes.Role, "Kassenwart")));
        // Kassenwart nur für einzelne Veranstaltungen: steht als restricted_role im Konto, die Kachel hängt an keiner Veranstaltung
        Assert.Equal(1, await CountFor(new Claim(RoleClaims.Restricted, "Kassenwart")));
        Assert.Equal(0, await CountFor(new Claim(ClaimTypes.Role, "Editor")));
    }

    [Fact]
    public async Task Alte_AnAus_Werte_gelten_weiter()
    {
        var (c, db) = Create("Admin");
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), AddonDockJson = """{"Kartenwerkstatt:kachel":true,"Kartenwerkstatt:menu":false}""" });
        await db.SaveChangesAsync();
        Assert.Equal(["Kartenwerkstatt:kachel@admin.dashboard", "SlotMachine:kachel@admin.dashboard"],
            Items(await c.GetDock(default)).Select(i => $"{i.Addon}:{i.Id}@{i.Slot}"));
    }

    [Fact]
    public async Task Einstellungsseite_nennt_Vorgabe_Wahl_und_ob_Einbetten_moeglich_ist()
    {
        var (c, _) = Create("Admin");
        await c.SaveDock(new() { ["Kartenwerkstatt:menu"] = Choice(AddonDisplay.Embedded, "admin.nav") }, default);
        var addons = ((IEnumerable<AddonInfoDto>)((OkObjectResult)await c.GetAddons(default)).Value!).ToList();
        var menu = addons.Single(a => a.Key == "Kartenwerkstatt").Items.Single(i => i.Id == "menu");
        Assert.Equal(["admin.settings.locations"], menu.DefaultSlots);
        Assert.Equal(["admin.nav"], menu.Slots);
        Assert.Equal((AddonDisplay.Page, AddonDisplay.Embedded, true), (menu.DefaultDisplay, menu.Display, menu.Embeddable));
        Assert.Empty(addons.Single(a => a.Key == "Kartenwerkstatt").Items.Single(i => i.Id == "kachel").DefaultSlots);
    }

    [Fact]
    public void Parse_liest_display_und_Stellen_fuer_Kacheln()
    {
        const string json = """
            { "dock": [
              { "id": "a", "type": "tile", "slots": ["orga.dashboard"], "label": "A", "path": "/a", "display": "embedded" },
              { "id": "b", "type": "menu", "slot": "site.nav", "label": "B", "path": "/b", "display": "fenster" }
            ] }
            """;
        var warnings = new List<string>();
        var m = AddonDocks.Parse(json, "Test", warnings)!;
        Assert.Equal((AddonSlots.OrgaDashboard, AddonDisplay.Embedded), (m.Dock[0].Slot, m.Dock[0].DefaultDisplay));
        Assert.Equal((AddonSlots.SiteNav, AddonDisplay.Page), (m.Dock[1].Slot, m.Dock[1].DefaultDisplay));
        Assert.Single(warnings);
    }
}
