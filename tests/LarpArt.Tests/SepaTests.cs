using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>
/// SEPA-Zeichensatz für Kontoinhaber und Verwendungszweck: beim Speichern abgelehnt, beim Einsetzen (Mail, Meine Buchung,
/// Rechnung, QR-Code) bereinigt.
/// </summary>
public class SepaTests
{
    static string Error(BadRequestObjectResult r) => (string)r.Value!.GetType().GetProperty("error")!.GetValue(r.Value)!;

    static AppDbContext Memory() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Theory]
    [InlineData("Musterveranstaltung 2026 - Erika Musterfrau - 42", "")]
    [InlineData("{{veranstaltung}} – {{vorname}} {{nachname}} – {{code}} für Zoë € ✦", "– ü ë € ✦")]
    [InlineData("Ticket #{{ticketnummer}}", "#")]
    [InlineData("Müller & Söhne", "ü & ö")]
    [InlineData("a/b-c?d:e(f).g,h'i+j\tk", "")]
    [InlineData("Drache 🐉🐉", "🐉")]
    public void Invalid_chars_are_listed_once_placeholders_ignored(string input, string expected)
    {
        Assert.Equal(expected, string.Join(" ", Sepa.InvalidChars(input, ignorePlaceholders: true)));
    }

    [Fact]
    public void Placeholders_count_only_when_asked()
    {
        Assert.Empty(Sepa.InvalidChars("{{vorname}}", ignorePlaceholders: true));
        Assert.Equal(["{", "}"], Sepa.InvalidChars("{{vorname}}"));
    }

    [Theory]
    [InlineData("{{veranstaltung}} – {{vorname}} {{nachname}} – {{code}} für Zoë € ✦", "{{veranstaltung}} - {{vorname}} {{nachname}} - {{code}} fuer Zoe")]
    [InlineData("Ticket #{{ticketnummer}}", "Ticket {{ticketnummer}}")]
    [InlineData("{{vorname}}{{nachname}}", "{{vorname}}{{nachname}}")]
    [InlineData("{{vorname}} & {{nachname}}", "{{vorname}} + {{nachname}}")]
    public void Clean_template_keeps_placeholders(string input, string expected)
    {
        Assert.Equal(expected, Sepa.CleanTemplate(input));
        Assert.Empty(Sepa.InvalidChars(Sepa.CleanTemplate(input), ignorePlaceholders: true));
    }

    [Fact]
    public void Purpose_is_cleaned_when_filled_in()
    {
        var payment = new PaymentRequestData("Betreff", "", "Orga", "DE89370400440532013000", "", null,
            "{{veranstaltung}} – {{vorname}} {{nachname}} – Ticket #{{ticketnummer}}", 14, null);
        Assert.Equal("Drachenfest Suedlande - Zoe Mueller - Ticket 42",
            payment.Purpose("Zoë", "Müller", "Drachenfest „Südlande“ ✦", 75m, null, "ABC", 42)?.Replace("'", ""));
        Assert.Equal("Drachenfest 'Suedlande' - Zoe Mueller - Ticket 42",
            payment.Purpose("Zoë", "Müller", "Drachenfest „Südlande“ ✦", 75m, null, "ABC", 42));

        // Nur verbotene Zeichen: kein Verwendungszweck (die Mail nennt dann keinen)
        Assert.Null((payment with { Verwendungszweck = "✦ €" }).Purpose("", "", "", 0m, null, "", null));
    }

    [Fact]
    public async Task Account_holder_with_invalid_chars_is_rejected()
    {
        await using var db = Memory();
        var controller = new PaymentRecipientsController(db, new ShopPaymentConfig(new ConfigurationManager()));

        var bad = Assert.IsType<BadRequestObjectResult>(
            await controller.Create(new PaymentRecipientRequest("Verein", "Müller & Söhne – Test", "DE89370400440532013000", null, null), default));
        Assert.Contains("ü & ö –", Error(bad));
        Assert.Empty(db.PaymentRecipients);

        var created = Assert.IsType<ObjectResult>(
            await controller.Create(new PaymentRecipientRequest("Verein", "Mueller + Soehne - Test", "DE89370400440532013000", null, null), default));
        var id = ((LarpArt.Domain.Entities.PaymentRecipient)created.Value!).Id;
        Assert.IsType<BadRequestObjectResult>(
            await controller.Update(id, new PaymentRecipientRequest("Verein", "Café €", "DE89370400440532013000", null, null), default));
        Assert.Equal("Mueller + Soehne - Test", db.PaymentRecipients.Single().Kontoinhaber);
    }

    [Fact]
    public async Task Purpose_template_with_invalid_chars_is_rejected_placeholders_are_fine()
    {
        await using var db = Memory();
        var controller = new SettingsController(db, Substitute.For<IEmailConfigService>(), Substitute.For<IFeatureFlagService>(),
            Substitute.For<IConfiguration>(), Substitute.For<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(),
            Substitute.For<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>());
        JsonElement Body(string purpose) =>
            JsonSerializer.SerializeToElement(new { subject = "Zahlung", introText = "", verwendungszweck = purpose, deadlineDays = 14 });

        var bad = Assert.IsType<BadRequestObjectResult>(
            await controller.UpdatePaymentRequestTemplate(Body("{{veranstaltung}} – {{vorname}} für Zoë € ✦"), default));
        Assert.Contains("– ü ë € ✦", Error(bad));
        Assert.Null(db.SiteSettings.SingleOrDefault()?.PaymentRequestTemplateJson);

        Assert.IsType<NoContentResult>(
            await controller.UpdatePaymentRequestTemplate(Body("{{veranstaltung}} - {{vorname}} {{nachname}} - Ticket {{ticketnummer}}"), default));
        Assert.NotNull(db.SiteSettings.Single().PaymentRequestTemplateJson);
    }
}
