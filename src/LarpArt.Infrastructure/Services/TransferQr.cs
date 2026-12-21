using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using MimeKit;

namespace LarpArt.Infrastructure.Services;

// QR-Code für die Überweisung (EPC-QR, European Payments Council, Version 002 — bekannt als GiroCode): Banking-Apps
// lesen daraus Empfänger, IBAN, Betrag und Verwendungszweck. Nur für SEPA-Überweisungen in Euro.
// Aufbau, je Zeile: BCD / 002 / 1 (UTF-8) / SCT / BIC (darf leer sein) / Name (max. 70) / IBAN / EUR<Betrag> /
// Zweckcode (leer) / strukturierte Referenz (leer) / Verwendungszweck (max. 140). Höchstens 331 Byte.
// Name und Verwendungszweck nur im SEPA-Zeichensatz (SepaText): Viele Banking-Apps lehnen andere Zeichen ab oder ersetzen sie
// selbst, obwohl der QR-Code UTF-8 erlaubt.
public static partial class TransferQr
{
    public const int MaxBytes = 331;
    public const int MaxName = 70;
    public const int MaxPurpose = 140;
    public const decimal MaxAmount = 999_999_999.99m;

    // Inhalt des QR-Codes, null wenn keine Überweisung möglich ist (Zahlungsart aus, IBAN ungültig, nichts offen).
    public static string? Payload(PaymentRequestData payment, decimal amount, string? purpose)
    {
        if (!payment.HasBankTransfer || amount <= 0 || amount > MaxAmount) return null;
        var iban = NormalizeIban(payment.Iban);
        if (!IsValidIban(iban)) return null;
        var name = SepaText(payment.Kontoinhaber);
        if (name.Length == 0) return null;
        if (name.Length > MaxName) name = name[..MaxName].TrimEnd();
        var bic = NormalizeIban(payment.Bic);
        if (!BicPattern().IsMatch(bic)) bic = "";

        var text = SepaText(purpose);
        if (text.Length > MaxPurpose) text = text[..MaxPurpose].TrimEnd();
        var head = $"BCD\n002\n1\nSCT\n{bic}\n{name}\n{iban}\nEUR{decimal.Round(amount, 2).ToString("0.00", CultureInfo.InvariantCulture)}\n\n\n";
        // Nach SepaText nur noch ASCII; zur Sicherheit trotzdem in Byte nachmessen, damit das Ganze in 331 Byte passt
        while (text.Length > 0 && Encoding.UTF8.GetByteCount(head + text) > MaxBytes)
            text = text[..^1].TrimEnd();
        return (head + text).TrimEnd('\n');
    }

    public static string? Svg(PaymentRequestData payment, decimal amount, string? purpose) =>
        Payload(payment, amount, purpose) is { } p ? TicketCodeRenderer.QrSvg(p, utf8: true) : null;

    // Für E-Mails: das Bild steht als data:-Adresse im Text (die Mailvorschau zeigt es so direkt); beim Versand macht
    // InlineImages.Embed daraus einen eingebetteten Anhang, weil viele Mailprogramme data:-Bilder nicht anzeigen.
    public static string? PngDataUri(PaymentRequestData payment, decimal amount, string? purpose) =>
        Payload(payment, amount, purpose) is { } p
            ? "data:image/png;base64," + Convert.ToBase64String(TicketCodeRenderer.QrPng(p, scale: 5, utf8: true))
            : null;

    public static string NormalizeIban(string? value) =>
        string.Concat((value ?? "").Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    // Prüfziffer nach ISO 13616 (Modulo 97): Ländercode und Prüfziffer ans Ende, Buchstaben als Zahlen (A = 10 …)
    public static bool IsValidIban(string? value)
    {
        var iban = NormalizeIban(value);
        if (!IbanPattern().IsMatch(iban)) return false;
        var rest = 0;
        foreach (var c in iban[4..] + iban[..4])
        {
            var digits = char.IsDigit(c) ? c - '0' : c - 'A' + 10;
            rest = digits >= 10 ? (rest * 100 + digits) % 97 : (rest * 10 + digits) % 97;
        }
        return rest == 1;
    }

    // Nur SEPA-Zeichensatz, siehe LarpArt.Application.Sepa
    public static string SepaText(string? value) => Sepa.Clean(value);

    static string OneLine(string? value) =>
        string.Join(' ', (value ?? "").Split((char[])['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")]
    private static partial Regex IbanPattern();

    [GeneratedRegex("^[A-Z]{6}[A-Z0-9]{2}([A-Z0-9]{3})?$")]
    private static partial Regex BicPattern();
}

// Bilder, die eine Vorlage als data:-Adresse mit data-embed="png" einfügt, beim Versand als eingebettete Anhänge (cid:)
// anhängen. Der Inhalt steht schon vollständig in der Mail — es wird nichts nachgeladen, deshalb ist hier keine
// Prüfung wie bei den Ticketcodes nötig.
public static partial class InlineImages
{
    public static string Embed(BodyBuilder body, string html) =>
        EmbedPattern().Replace(html, m =>
        {
            byte[] png;
            try { png = Convert.FromBase64String(m.Groups[2].Value); }
            catch (FormatException) { return m.Value; }
            var id = "inline-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png))[..16].ToLowerInvariant();
            if (!body.LinkedResources.Any(r => r.ContentId == id))
            {
                var resource = body.LinkedResources.Add($"{id}.png", png, new ContentType("image", "png"));
                resource.ContentId = id;
            }
            return $"{m.Groups[1].Value}cid:{id}\"";
        });

    [GeneratedRegex(@"(<img data-embed=""png"" src="")data:image/png;base64,([A-Za-z0-9+/=]+)""")]
    private static partial Regex EmbedPattern();
}
