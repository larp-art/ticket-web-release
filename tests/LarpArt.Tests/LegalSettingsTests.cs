using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Rechtliches: Zuordnung von Impressum/Datenschutz/Teilnahmebedingungen, Rückfall auf die üblichen Slugs,
/// Status je Seite und Prüfung des Sicherheitskontakts.</summary>
public class LegalSettingsTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private LegalController Controller() => new(db)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test")) },
        },
    };

    static readonly string LongText = string.Join(' ', Enumerable.Repeat("Verantwortlich für diese Website ist der Verein.", 8));
    static string Blocks(string html) => JsonSerializer.Serialize(new[] { new { id = "b1", type = "text", html } });

    private async Task<Page> AddPage(string slug, bool published = true, string? content = null)
    {
        var page = new Page { Id = Guid.NewGuid(), Slug = slug, Title = slug, IsPublished = published, Content = content ?? Blocks($"<p>{LongText}</p>") };
        db.Pages.Add(page);
        await db.SaveChangesAsync();
        return page;
    }

    private async Task<LegalPublic> PublicAsync() =>
        Assert.IsType<LegalPublic>(Assert.IsType<OkObjectResult>(await Controller().Get(CancellationToken.None)).Value);

    [Fact]
    public async Task Without_assignment_the_usual_slugs_are_used()
    {
        await AddPage("impressum");
        await AddPage("datenschutz", published: false);
        var legal = await PublicAsync();
        Assert.Equal("impressum", legal.Imprint?.Slug);
        Assert.Null(legal.Privacy);   // unveröffentlicht zählt öffentlich nicht
        Assert.Null(legal.Terms);
    }

    [Fact]
    public async Task Assigned_pages_win_over_the_usual_slugs()
    {
        await AddPage("impressum");
        var privacy = await AddPage("privacy-policy");
        var terms = await AddPage("teilnahmebedingungen");
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), PrivacyPageId = privacy.Id, TermsPageId = terms.Id, SecurityContact = "security@example.org" });
        await db.SaveChangesAsync();

        var legal = await PublicAsync();
        Assert.Equal("impressum", legal.Imprint?.Slug);
        Assert.Equal("privacy-policy", legal.Privacy?.Slug);
        Assert.Equal("teilnahmebedingungen", legal.Terms?.Slug);
        Assert.Equal("security@example.org", legal.SecurityContact);
    }

    [Fact]
    public void Status_detects_missing_unpublished_placeholder_and_ok()
    {
        Assert.Equal(LegalStatus.Missing, LegalController.StatusOf(null));
        Assert.Equal(LegalStatus.Unpublished, LegalController.StatusOf(new Page { IsPublished = false, Content = Blocks(LongText) }));
        Assert.Equal(LegalStatus.Placeholder, LegalController.StatusOf(new Page { IsPublished = true, Content = Blocks("<p>Kommt bald.</p>") }));
        Assert.Equal(LegalStatus.Placeholder, LegalController.StatusOf(new Page { IsPublished = true, Content = Blocks($"<p>{LongText} Kontakt: [Kontakt der Orga]</p>") }));
        Assert.Equal(LegalStatus.Ok, LegalController.StatusOf(new Page { IsPublished = true, Content = Blocks($"<p>{LongText}</p>") }));
        // Technische Felder (id, type, Bild-Adressen) zählen nicht als Text
        Assert.Equal(LegalStatus.Placeholder, LegalController.StatusOf(new Page
        {
            IsPublished = true,
            Content = JsonSerializer.Serialize(new[] { new { id = new string('x', 300), type = "image", url = "https://example.org/" + new string('y', 300) } }),
        }));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("security@example.org", true)]
    [InlineData("https://example.org/security", true)]
    [InlineData("kein kontakt", false)]
    [InlineData("ftp://example.org", false)]
    [InlineData("a@b", false)]
    public void Security_contact_must_be_mail_or_web_address(string? contact, bool valid) =>
        Assert.Equal(valid, LegalController.SecurityContactProblem(contact) == null);

    [Fact]
    public async Task Update_saves_and_rejects_unknown_pages_and_bad_contact()
    {
        var imprint = await AddPage("impressum");
        var ctrl = Controller();

        Assert.IsType<BadRequestObjectResult>(await ctrl.Update(new LegalSettingsRequest(Guid.NewGuid(), null, null, null), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(await ctrl.Update(new LegalSettingsRequest(imprint.Id, null, null, "irgendwas"), CancellationToken.None));
        Assert.Empty(db.SiteSettings);

        Assert.IsType<NoContentResult>(await ctrl.Update(new LegalSettingsRequest(imprint.Id, null, null, "  security@example.org "), CancellationToken.None));
        var settings = await db.SiteSettings.SingleAsync();
        Assert.Equal(imprint.Id, settings.ImprintPageId);
        Assert.Equal("security@example.org", settings.SecurityContact);
    }

    [Fact]
    public async Task Admin_view_reports_status_and_features()
    {
        await AddPage("datenschutz", content: Blocks("<p>[Platzhalter]</p>"));
        db.BlacklistEntries.Add(new BlacklistEntry { FirstName = "A", LastName = "B", Reason = "x" });
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), GoogleAnalyticsId = "G-TEST" });
        await db.SaveChangesAsync();

        var json = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(await Controller().GetAdmin(CancellationToken.None)).Value);
        Assert.Contains("\"Imprint\":{\"PageId\":null,\"Slug\":null,\"Title\":null,\"Assigned\":false,\"Status\":\"missing\"}", json);
        Assert.Contains("\"Status\":\"placeholder\"", json);
        Assert.Contains("\"Analytics\":true", json);
        Assert.Contains("\"Blacklist\":true", json);
        Assert.Contains("\"Tickets\":false", json);
    }
}
