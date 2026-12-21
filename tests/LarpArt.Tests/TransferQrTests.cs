using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MimeKit;
using NSubstitute;
using Xunit;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace LarpArt.Tests;

// QR-Code für die Überweisung (EPC-QR): Inhalt nach Vorgabe, in Zahlungsaufforderung und Bestätigung, beim Versand als
// eingebettetes Bild, und die aktuelle Zahlungsaufforderung auf Meine Buchung
public class TransferQrTests
{
    // Gültige Beispiel-IBAN (Prüfziffer stimmt); DE12345678901234567890 aus anderen Tests ist ungültig
    const string Iban = "DE89370400440532013000";

    static PaymentRequestData Payment(string iban = Iban, string bic = "COBADEFFXXX", string holder = "Orga e.V.",
        bool bankTransfer = true, string? purpose = "Ticket #{{ticketnummer}}") =>
        new("Zahlung", "", holder, iban, bic, null, purpose, 14, null, BankTransfer: bankTransfer);

    [Fact]
    public void Payload_follows_the_epc_format()
    {
        var payload = TransferQr.Payload(Payment(), 80m, "Ticket #12 Max Muster");

        Assert.Equal("BCD\n002\n1\nSCT\nCOBADEFFXXX\nOrga e.V.\nDE89370400440532013000\nEUR80.00\n\n\nTicket 12 Max Muster", payload);
    }

    [Fact]
    public void Payload_normalizes_iban_and_skips_a_malformed_bic()
    {
        var payload = TransferQr.Payload(Payment(iban: "de89 3704 0044 0532 0130 00", bic: "KEIN-BIC"), 12.5m, null)!;
        var lines = payload.Split('\n');

        Assert.Equal("", lines[4]);
        Assert.Equal(Iban, lines[6]);
        Assert.Equal("EUR12.50", lines[7]);
        Assert.Equal(8, lines.Length); // ohne Verwendungszweck enden die Zeilen beim Betrag
    }

    [Theory]
    [InlineData("DE89370400440532013001")] // Prüfziffer falsch
    [InlineData("DE12345678901234567890")]
    [InlineData("")]
    public void No_payload_for_an_invalid_iban(string iban) => Assert.Null(TransferQr.Payload(Payment(iban: iban), 80m, null));

    [Fact]
    public void No_payload_without_bank_transfer_or_open_amount()
    {
        Assert.Null(TransferQr.Payload(Payment(bankTransfer: false), 80m, null));
        Assert.Null(TransferQr.Payload(Payment(), 0m, null));
        Assert.Null(TransferQr.Payload(Payment(holder: "  "), 80m, null));
    }

    [Theory]
    [InlineData("AT611904300234573201", true)]
    [InlineData("CH9300762011623852957", true)]
    [InlineData("GB82WEST12345698765432", true)]
    [InlineData("GB82WEST12345698765433", false)]
    public void Iban_check_digits(string iban, bool valid) => Assert.Equal(valid, TransferQr.IsValidIban(iban));

    [Fact]
    public void Long_name_and_purpose_are_cut_to_the_limits_and_fit_331_bytes()
    {
        var payload = TransferQr.Payload(Payment(holder: new string('N', 90)), 80m, string.Join(" ", Enumerable.Repeat("Übernachtung", 20)))!;
        var lines = payload.Split('\n');

        Assert.Equal(70, lines[5].Length);
        Assert.True(lines[10].Length <= TransferQr.MaxPurpose);
        Assert.True(Encoding.UTF8.GetByteCount(payload) <= TransferQr.MaxBytes);
    }

    [Fact]
    public void Line_breaks_in_purpose_become_spaces()
    {
        var payload = TransferQr.Payload(Payment(), 80m, "Ticket 12\r\nMax\tMuster")!;
        Assert.EndsWith("\nTicket 12 Max Muster", payload);
    }

    [Fact]
    public void Qr_code_carries_umlauts_spelled_out_in_the_sepa_character_set()
    {
        var payment = Payment(holder: "Lärmschutz Größe e.V.");
        var payload = TransferQr.Payload(payment, 80m, "Ticket für Jörg")!;
        var lines = payload.Split('\n');
        Assert.Equal("Laermschutz Groesse e.V.", lines[5]);
        Assert.Equal("Ticket fuer Joerg", lines[10]);

        var png = TicketCodeRenderer.QrPng(payload, scale: 4, utf8: true);
        Assert.Equal(payload, DecodeQr(png));
    }

    [Theory]
    [InlineData("Müller & Söhne GbR", "Mueller + Soehne GbR")]
    [InlineData("STRAẞE Weiß", "STRASSE Weiss")]
    [InlineData("Café Émile – Ticket #12", "Cafe Emile - Ticket 12")]
    [InlineData("„Drachenfest“ 2027: Anna’s Ticket (Zelt_3)", "'Drachenfest' 2027: Anna's Ticket (Zelt-3)")]
    [InlineData("Max@Muster; 50% ✦ 🐉 €", "Max Muster 50")]
    [InlineData("Łódź Øresund Æsir", "Lodz Oresund Aesir")]
    [InlineData("a/b-c?d:e(f).g,h'i+j", "a/b-c?d:e(f).g,h'i+j")]
    [InlineData("  \t ", "")]
    public void Sepa_text_keeps_only_allowed_characters(string input, string expected)
    {
        Assert.Equal(expected, TransferQr.SepaText(input));
    }

    [Fact]
    public void Every_character_in_the_payload_is_in_the_sepa_set()
    {
        var payload = TransferQr.Payload(Payment(holder: "Verein „Grüne Wölfe“ & Co. 🐺"), 80m, "Ticket №7 für Zoë – Lager ✦ Süd {Nord} [x] <y> ½")!;
        var allowed = new System.Text.RegularExpressions.Regex(@"^[A-Za-z0-9/\-?:().,'+ ]*$");
        foreach (var line in payload.Split('\n')) Assert.Matches(allowed, line);
        Assert.Equal("Verein 'Gruene Woelfe' + Co.", payload.Split('\n')[5]);
    }

    [Fact]
    public void Name_from_only_invalid_characters_gives_no_qr_code()
    {
        Assert.Null(TransferQr.Payload(Payment(holder: "🐉🐉"), 80m, "Ticket"));
    }

    // ── Mail ──────────────────────────────────────────────────────────────

    [Fact]
    public void Payment_request_mail_shows_qr_for_the_amount_due()
    {
        var mail = new EmailTemplateService().PaymentRequest("Con", "Max", "Muster", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], Payment(), ticketNumber: 12, paidAmount: 30m);

        Assert.Contains("""<img data-embed="png" src="data:image/png;base64,""", mail.HtmlBody);
        Assert.Contains("QR-Code für die Überweisung", mail.HtmlBody);
        Assert.Contains("50,00", mail.HtmlBody);
    }

    [Fact]
    public void Confirmation_mail_with_payment_data_shows_qr()
    {
        var mail = new EmailTemplateService().ConfirmedEmail("Con", "Max", "Muster", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], Payment());

        Assert.Contains("data-embed=\"png\"", mail.HtmlBody);
    }

    [Fact]
    public void No_qr_in_mail_for_invalid_iban_or_paypal_only()
    {
        var templates = new EmailTemplateService();
        var invalid = templates.PaymentRequest("Con", "Max", "Muster", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], Payment(iban: "DE12345678901234567890"));
        var payPalOnly = templates.PaymentRequest("Con", "Max", "Muster", "CODE", "https://example.com",
            [new PriceItem("Ticket", 80m)], Payment(bankTransfer: false) with { PayPalMeName = "orga" });

        Assert.DoesNotContain("data-embed", invalid.HtmlBody);
        Assert.DoesNotContain("data-embed", payPalOnly.HtmlBody);
    }

    [Fact]
    public void Sending_turns_marked_data_images_into_embedded_attachments()
    {
        var png = TicketCodeRenderer.QrPng("Test", scale: 2);
        var data = "data:image/png;base64," + Convert.ToBase64String(png);
        var html = $"""<p>A</p><img data-embed="png" src="{data}" alt="x"><img data-embed="png" src="{data}" alt="y"><img src="{data}">""";
        var body = new BodyBuilder();

        var result = InlineImages.Embed(body, html);

        var resource = Assert.IsType<MimePart>(Assert.Single(body.LinkedResources));
        Assert.Equal(2, result.Split($"src=\"cid:{resource.ContentId}\"").Length - 1);
        // ohne Kennzeichnung bleibt ein Bild, wie es ist
        Assert.Contains($"<img src=\"{data}\">", result);
        using var stream = new MemoryStream();
        resource.Content.DecodeTo(stream);
        Assert.Equal(png, stream.ToArray());
    }

    // ── Meine Buchung ─────────────────────────────────────────────────────

    const string Mail = "max@example.com";
    const string Code = "QRCODE12";

    static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    static Registration Seed(AppDbContext db, string status = "Confirmed", decimal? paid = null, string iban = Iban)
    {
        var bank = new PaymentRecipient { Id = Guid.NewGuid(), Name = "Konto", Kontoinhaber = "Orga e.V.", Iban = iban, Bic = "COBADEFFXXX" };
        db.PaymentRecipients.Add(bank);
        db.SiteSettings.Add(new SiteSettings
        {
            Id = Guid.NewGuid(), DefaultPaymentRecipientId = bank.Id,
            PaymentRequestTemplateJson = """{"subject":"Zahlung","introText":"","verwendungszweck":"Ticket #{{ticketnummer}} {{nachname}}","deadlineDays":14}""",
        });
        var ev = new Event { Id = Guid.NewGuid(), Title = "Sommerlarp", Slug = "sommerlarp", IsPublished = true, StartDate = DateTime.UtcNow.AddDays(60) };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80m };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Muster", Email = Mail, CryptCode = Code,
            ParticipantCategoryId = cat.Id, Status = status, PaidAmount = paid, TicketNumber = 12,
            PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-1),
        };
        db.Registrations.Add(reg);
        db.SaveChanges();
        return reg;
    }

    static TicketPortalController Portal(AppDbContext db)
    {
        var mail = Substitute.For<IEmailService>();
        return new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, new EmailOutboxService(db, mail),
            new EmailTemplateService(), Substitute.For<IEmailConfigService>(), new PaymentRecipientService(db))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
    }

    static async Task<JsonElement> Current(AppDbContext db)
    {
        var ok = Assert.IsType<OkObjectResult>(await Portal(db).CurrentPaymentRequest(new PaymentDataRequestBody(Mail, Code), CancellationToken.None));
        return JsonSerializer.SerializeToElement(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    [Fact]
    public async Task Current_payment_request_shows_amount_bank_data_and_qr()
    {
        using var db = CreateDb();
        Seed(db);

        var json = await Current(db);

        Assert.Equal(80m, json.GetProperty("amountDue").GetDecimal());
        var bank = json.GetProperty("bankTransfer");
        Assert.Equal(Iban, bank.GetProperty("iban").GetString());
        Assert.Equal("Ticket 12 Muster", bank.GetProperty("purpose").GetString());   // wie im QR-Code nur SEPA-Zeichen
        Assert.StartsWith("<svg", bank.GetProperty("qrSvg").GetString());
        Assert.Equal(JsonValueKind.String, json.GetProperty("deadline").ValueKind);
        // nur angezeigt, nichts verschickt
        Assert.Empty(db.EmailOutbox);
    }

    [Fact]
    public async Task Current_payment_request_subtracts_what_was_paid()
    {
        using var db = CreateDb();
        Seed(db, "PartialPayment", paid: 30m);

        var json = await Current(db);

        Assert.Equal(50m, json.GetProperty("amountDue").GetDecimal());
        Assert.Equal(30m, json.GetProperty("paid").GetDecimal());
    }

    [Fact]
    public async Task Current_payment_request_follows_the_current_price()
    {
        using var db = CreateDb();
        Seed(db);
        Assert.Equal(80m, (await Current(db)).GetProperty("amountDue").GetDecimal());

        // Preis der Ticketart geändert (z.B. neue Preisstufe): neu laden zeigt den neuen Betrag
        db.Set<EventParticipantCategory>().Single().Price = 95m;
        db.SaveChanges();

        Assert.Equal(95m, (await Current(db)).GetProperty("amountDue").GetDecimal());
    }

    [Fact]
    public async Task Invalid_iban_shows_bank_data_without_qr()
    {
        using var db = CreateDb();
        Seed(db, iban: "DE12345678901234567890");

        var bank = (await Current(db)).GetProperty("bankTransfer");

        Assert.Equal(JsonValueKind.Null, bank.GetProperty("qrSvg").ValueKind);
    }

    [Theory]
    [InlineData("Paid", 80.0)]
    [InlineData("Pending", null)]
    public async Task Paid_or_unconfirmed_ticket_has_no_current_payment_request(string status, double? paid)
    {
        using var db = CreateDb();
        Seed(db, status, (decimal?)paid);

        Assert.IsType<ConflictObjectResult>(await Portal(db).CurrentPaymentRequest(new PaymentDataRequestBody(Mail, Code), CancellationToken.None));
    }

    [Fact]
    public async Task Wrong_code_is_not_found()
    {
        using var db = CreateDb();
        Seed(db);

        Assert.IsType<NotFoundObjectResult>(await Portal(db).CurrentPaymentRequest(new PaymentDataRequestBody(Mail, "FALSCH99"), CancellationToken.None));
    }

    // Unser PNG: 8-Bit-Graustufen, eine IDAT, jede Zeile mit Filterbyte 0 (siehe TicketCodeRenderer.ToPng)
    static string? DecodeQr(byte[] png)
    {
        var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        var height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        var pos = 8;
        byte[]? idat = null;
        while (pos < png.Length)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IDAT") idat = png[(pos + 8)..(pos + 8 + len)];
            pos += 12 + len;
        }
        using var z = new ZLibStream(new MemoryStream(idat!), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var rows = raw.ToArray();
        var gray = new byte[width * height];
        for (var y = 0; y < height; y++)
            Array.Copy(rows, y * (width + 1) + 1, gray, y * width, width);

        var bitmap = new BinaryBitmap(new HybridBinarizer(new RGBLuminanceSource(gray, width, height, RGBLuminanceSource.BitmapFormat.Gray8)));
        return new QRCodeReader().decode(bitmap)?.Text;
    }
}
