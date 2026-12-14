using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Die früheren englischen Eingabefelder wandern in die Inhaltsübersetzungen, ohne dass Text verloren geht.</summary>
public class EnglishFieldsImportTests : IDisposable
{
    readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose() => db.Dispose();

    string? Translation(string german) =>
        db.ContentTranslations.SingleOrDefault(c => c.Language == "en" && c.SourceHash == ContentTranslation.HashOf(german))?.Value;

    [Fact]
    public async Task Englische_Felder_der_Veranstaltung_werden_uebernommen_und_geleert()
    {
        var ev = new Event { Title = "Sommerlager", TitleEn = "Summer camp", Slug = "s", Description = "Ein Lager", DescriptionEn = "A camp", NoteEn = "Only English" };
        db.Events.Add(ev);
        await db.SaveChangesAsync();

        var result = await EnglishFieldsImport.RunAsync(db);

        Assert.Equal(2, result.Moved);
        Assert.Equal(1, result.Kept);
        Assert.Equal("Summer camp", Translation("Sommerlager"));
        Assert.Equal("A camp", Translation("Ein Lager"));
        Assert.Null(ev.TitleEn);
        Assert.Null(ev.DescriptionEn);
        // Ohne deutschen Text gibt es nichts, worunter die Übersetzung stehen könnte: Das Feld bleibt
        Assert.Equal("Only English", ev.NoteEn);

        // Zweiter Lauf findet nur noch das stehen gelassene Feld
        var again = await EnglishFieldsImport.RunAsync(db);
        Assert.Equal(0, again.Moved);
        Assert.Equal(2, db.ContentTranslations.Count());
    }

    [Fact]
    public async Task Anders_uebersetzter_gleicher_Text_bleibt_im_alten_Feld()
    {
        db.Events.Add(new Event { Title = "Anmeldung", TitleEn = "Registration", Slug = "a" });
        var second = new Event { Title = "Anmeldung", TitleEn = "Sign-up", Slug = "b" };
        var third = new Event { Title = "Anmeldung", TitleEn = "Registration", Slug = "c" };
        db.Events.AddRange(second, third);
        await db.SaveChangesAsync();

        await EnglishFieldsImport.RunAsync(db);

        Assert.Equal("Registration", Translation("Anmeldung"));
        Assert.Equal("Sign-up", second.TitleEn);
        Assert.Null(third.TitleEn);
    }

    [Fact]
    public async Task Gleich_aufgebaute_Seite_wird_Text_fuer_Text_uebernommen()
    {
        var page = new Page
        {
            Title = "Regeln", TitleEn = "Rules", Slug = "regeln",
            Content = """[{"id":"1","type":"richtext","width":"full","border":false,"heading":"Hallo","content":"<p>Text</p>"},{"id":"2","type":"image","width":"full","border":false,"url":"/a.png","alt":"Bild","images":[{"id":"x","url":"/a.png","alt":"Bild"}]}]""",
            ContentEn = """[{"id":"9","type":"richtext","width":"full","border":false,"heading":"Hello","content":"<p>Words</p>"},{"id":"8","type":"image","width":"full","border":false,"url":"/a.png","alt":"Picture","images":[{"id":"y","url":"/a.png","alt":"Picture"}]}]""",
        };
        db.Pages.Add(page);
        await db.SaveChangesAsync();

        await EnglishFieldsImport.RunAsync(db);

        Assert.Null(page.TitleEn);
        Assert.Null(page.ContentEn);
        Assert.Equal("Hello", Translation("Hallo"));
        Assert.Equal("<p>Words</p>", Translation("<p>Text</p>"));
        Assert.Equal("Picture", Translation("Bild"));
    }

    [Theory]
    // anderes Bild
    [InlineData("""[{"id":"1","type":"image","url":"/a.png","alt":"Bild"}]""", """[{"id":"1","type":"image","url":"/b.png","alt":"Picture"}]""")]
    // anderer Aufbau
    [InlineData("""[{"id":"1","type":"richtext","content":"A"}]""", """[{"id":"1","type":"richtext","content":"A"},{"id":"2","type":"richtext","content":"B"}]""")]
    // englischer Text ohne deutsches Gegenstück
    [InlineData("""[{"id":"1","type":"richtext","content":"A"}]""", """[{"id":"1","type":"richtext","content":"A","heading":"Extra"}]""")]
    // ältere Seite aus einem einzigen HTML-Text
    [InlineData("<p>Alt</p>", "<p>Old</p>")]
    public async Task Abweichende_englische_Seite_bleibt_wie_sie_ist(string german, string english)
    {
        var page = new Page { Title = "Seite", Slug = "seite", Content = german, ContentEn = english };
        db.Pages.Add(page);
        await db.SaveChangesAsync();

        await EnglishFieldsImport.RunAsync(db);

        Assert.Equal(english, page.ContentEn);
    }
}
