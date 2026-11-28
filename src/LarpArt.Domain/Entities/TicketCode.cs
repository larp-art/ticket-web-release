using System.Globalization;
using System.Numerics;

namespace LarpArt.Domain.Entities;

// Ticketkennung für den Check-In (QR-Code / Strichcode). Grundlage ist Registration.CheckInToken
// — ein eigener 128-Bit-Zufallswert, bewusst NICHT die Registration.Id (die steht in Admin-URLs,
// Exporten und Logs) und nicht der CryptCode (der öffnet das Teilnehmerportal). Der Token lässt
// sich im Admin neu ausstellen, dann ist der alte Code ungültig.
//
// Kodiert wird ausschließlich mit Ziffern: 39 Stellen (128 Bit dezimal, links mit Nullen aufgefüllt)
// plus Luhn-Prüfziffer = 40 Stellen. Handscanner "tippen" den Inhalt als Tastatur — Buchstaben und
// Sonderzeichen werden bei deutschem Tastaturlayout verdreht, Ziffern kommen überall richtig an.
// Ziffern passen außerdem in den kompakten Numerik-Modus des QR-Codes und in Code128-C.
public static class TicketCode
{
    public const int Length = 40;

    // Darstellung auf dem Ticket (Event.TicketCodeFormat). Die Ticketnummer steht immer dabei;
    // hinter QR-Code und Strichcode steckt derselbe Token.
    public const string FormatNumber = "Number";
    public const string FormatQr = "Qr";
    public const string FormatBarcode = "Barcode";
    public const string FormatQrAndBarcode = "QrAndBarcode";

    public static readonly string[] Formats = [FormatNumber, FormatQr, FormatBarcode, FormatQrAndBarcode];

    public static bool ShowsQr(string? format) => format is FormatQr or FormatQrAndBarcode;
    public static bool ShowsBarcode(string? format) => format is FormatBarcode or FormatQrAndBarcode;

    // Code geht mit der Mail "Zahlung eingegangen" raus: so eingestellt, mit QR/Strichcode und nur mit eingeschaltetem Check-In
    public static bool InEmail(Event ev) => ev.TicketCodeInEmail && ev.TicketCodeFormat != FormatNumber && EventModules.On(ev, EventModules.CheckIn);

    public static string Encode(Guid token)
    {
        var value = new BigInteger(token.ToByteArray(bigEndian: true), isUnsigned: true, isBigEndian: true);
        var digits = value.ToString(CultureInfo.InvariantCulture).PadLeft(Length - 1, '0');
        return digits + LuhnCheckDigit(digits);
    }

    // Nimmt auch Eingaben mit Leer- oder Trennzeichen an (abgetippt oder aus einem Scanner mit Suffix).
    public static bool TryDecode(string? input, out Guid token)
    {
        token = Guid.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var digits = new string(input.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length != Length || input.Any(c => char.IsAsciiLetter(c))) return false;

        var payload = digits[..^1];
        if (LuhnCheckDigit(payload) != digits[^1]) return false;

        var value = BigInteger.Parse(payload, CultureInfo.InvariantCulture);
        var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (bytes.Length > 16) return false;

        var full = new byte[16];
        bytes.CopyTo(full, 16 - bytes.Length);
        token = new Guid(full, bigEndian: true);
        return true;
    }

    private static char LuhnCheckDigit(string digits)
    {
        var sum = 0;
        var doubleIt = true;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i] - '0';
            if (doubleIt)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
            doubleIt = !doubleIt;
        }
        return (char)('0' + (10 - sum % 10) % 10);
    }
}
