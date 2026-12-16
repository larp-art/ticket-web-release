using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Stellt Sprachen und Texte für alle um: läuft deshalb allein, nicht neben anderen Tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class LanguageStateCollection
{
    public const string Name = "Sprachen und Texte (globaler Zustand)";
}

/// <summary>Einstellungen → Sprachen &amp; Texte: Sprachen einrichten, Texte anpassen, Inhalte übersetzen.</summary>
[Collection(LanguageStateCollection.Name)]
public class TextsControllerTests : IDisposable
{
    readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    readonly TextsController controller;

    public TextsControllerTests() => controller = new TextsController(db);

    public void Dispose()
    {
        // Zustand für alle folgenden Tests zurück auf die Vorgabe
        Languages.Configure(Languages.German, [], []);
        TextCatalog.SetOverrides([]);
        TextCatalog.SetContent([]);
        db.Dispose();
    }

    static T Value<T>(IActionResult result) => (T)Assert.IsType<OkObjectResult>(result).Value!;

    [Fact]
    public async Task Angepasster_Servertext_gilt_sofort_und_laesst_sich_zuruecksetzen()
    {
        var change = new TextsController.TextChange(TextOverride.AreaServer, "de", "format.yes", "Jawohl");
        Assert.IsType<NoContentResult>(await controller.SaveTexts([change], default));
        Assert.Equal("Jawohl", L.T("format.yes"));
        using (L.Use("en")) Assert.Equal("Yes", L.T("format.yes"));

        Assert.IsType<NoContentResult>(await controller.SaveTexts([change with { Value = "" }], default));
        Assert.Equal("Ja", L.T("format.yes"));
        Assert.Empty(db.TextOverrides);
    }

    [Fact]
    public async Task Unbekannter_Serverschluessel_wird_abgelehnt()
    {
        var result = await controller.SaveTexts([new(TextOverride.AreaServer, "de", "gibt.es.nicht", "x")], default);
        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(db.TextOverrides);
    }

    [Fact]
    public async Task Texte_der_Oberflaeche_kommen_je_Sprache_zurueck()
    {
        await controller.SaveTexts([
            new(TextOverride.AreaUi, "de", "public.registration.title", "Anmelden!"),
            new(TextOverride.AreaUi, "en", "public.registration.title", "Sign up!"),
            new(TextOverride.AreaServer, "en", "format.yes", "Aye"),
        ], default);

        var en = Value<Dictionary<string, string>>(await controller.GetUiTexts("en", default));
        Assert.Equal("Sign up!", Assert.Single(en).Value);
        Assert.Equal("Anmelden!", Value<Dictionary<string, string>>(await controller.GetUiTexts("de", default))["public.registration.title"]);
    }

    [Fact]
    public async Task Eigene_Sprache_faellt_auf_Englisch_dann_Deutsch_zurueck_und_nimmt_eigene_Texte()
    {
        var saved = await controller.SaveLanguageSettings(new("de", [new("pl", "Polski", true)]), default);
        Assert.IsType<OkObjectResult>(saved);
        Assert.True(Languages.IsActive("pl"));

        using (L.Use("pl"))
        {
            Assert.Equal("pl", L.Language);
            Assert.Equal("Yes", L.T("format.yes"));
        }
        await controller.SaveTexts([new(TextOverride.AreaServer, "pl", "format.yes", "Tak")], default);
        using (L.Use("pl")) Assert.Equal("Tak", L.T("format.yes"));
    }

    [Fact]
    public async Task Standardsprache_Englisch_gilt_ohne_Angabe_und_laesst_sich_nicht_abschalten()
    {
        await controller.SaveLanguageSettings(new("en", [new("en", null, false), new("de", null, true)]), default);
        Assert.Equal("en", Languages.Default);
        Assert.Equal("Yes", L.T("format.yes"));
        Assert.True(Languages.IsActive("en"));
        Assert.Equal("en", (await db.SiteSettings.SingleAsync()).DefaultLanguage);
    }

    [Fact]
    public async Task Abgeschaltete_Sprache_wird_nicht_mehr_angeboten()
    {
        await controller.SaveLanguageSettings(new("de", [new("en", null, false)]), default);
        Assert.False(Languages.IsActive("en"));
        using (L.Use("en")) Assert.Equal("Ja", L.T("format.yes"));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("deutsch")]
    [InlineData("p l")]
    public async Task Ungueltiger_Sprachcode_wird_abgelehnt(string code) =>
        Assert.IsType<BadRequestObjectResult>(await controller.SaveLanguageSettings(new("de", [new(code, "X", true)]), default));

    [Fact]
    public async Task Inhalt_wird_ueber_den_Ausgangstext_uebersetzt()
    {
        await controller.SaveContent([new("en", "  Vollzahler\r\n", "Full price")], default);

        using (L.Use("en")) Assert.Equal("Full price", L.Content("Vollzahler"));
        Assert.Equal("Vollzahler", L.Content("Vollzahler"));

        var found = Value<Dictionary<string, string>>(controller.TranslateContent("en", new(["Vollzahler", "Unbekannt"])));
        Assert.Equal("Full price", Assert.Single(found).Value);

        await controller.SaveContent([new("en", "Vollzahler", null)], default);
        using (L.Use("en")) Assert.Equal("Vollzahler", L.Content("Vollzahler"));
        Assert.Empty(db.ContentTranslations);
    }

    [Fact]
    public async Task Eigene_Inhalte_werden_mit_Fundstelle_gesammelt()
    {
        var ev = new Event { Id = Guid.NewGuid(), Title = "Drachenfest", Slug = "drachenfest" };
        db.Events.Add(ev);
        db.TicketTypes.Add(new TicketType { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Vollzahler" });
        db.RegistrationFields.Add(new RegistrationField { Id = Guid.NewGuid(), EventId = ev.Id, Label = "Allergien", OptionsJson = "[\"Nüsse\",\"Gluten\"]" });
        await db.SaveChangesAsync();

        var sources = await ContentSources.CollectAsync(db, default);

        Assert.Contains(sources, s => s.Source == "Vollzahler" && s.Origins.Any(o => o.Kind == "ticketType.name" && o.Context == "Drachenfest"));
        Assert.Contains(sources, s => s.Source == "Nüsse" && s.Origins.Any(o => o.Kind == "field.option"));
        Assert.Contains(sources, s => s.Source == "Allergien");
    }

    [Fact]
    public async Task Seiteninhalt_Texte_der_Bloecke_ohne_die_Parameter_eines_Addon_Widgets()
    {
        db.Pages.Add(new Page
        {
            Id = Guid.NewGuid(), Title = "Rückblick", Slug = "rueckblick",
            Content = """
                [{"id":"g","type":"image-gallery","heading":"Bilder vom Fest","images":[{"url":"/uploads/a.jpg","alt":"Das Lager","caption":"Am Abend"}]},
                 {"id":"w","type":"addon-widget","heading":"Unsere Highlights","addon":"Shop","widget":"highlights","params":{"title":"Wintersachen","label":"Neu","group":"winter"}}]
                """,
        });
        await db.SaveChangesAsync();

        var sources = (await ContentSources.CollectAsync(db, default)).Select(s => s.Source).ToList();

        Assert.Contains("Bilder vom Fest", sources);
        Assert.Contains("Das Lager", sources);
        Assert.Contains("Am Abend", sources);
        Assert.Contains("Unsere Highlights", sources);
        Assert.DoesNotContain("Wintersachen", sources);
        Assert.DoesNotContain("Neu", sources);
    }
}
