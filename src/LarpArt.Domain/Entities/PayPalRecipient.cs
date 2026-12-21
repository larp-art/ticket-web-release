using System.Globalization;
using System.Text.RegularExpressions;

namespace LarpArt.Domain.Entities;

// PayPal-Empfänger (PayPal.Me-Name) als eigene Zahlungsart neben den IBAN-Empfängern (PaymentRecipient). Bewusst eigene
// Entität: andere Felder, andere Prüfung, und die IBAN-Logik (Empfänger-Kette Standard -> Event -> Kategorie) bleibt
// unberührt. Welches Event PayPal anbietet und mit welchem Empfänger, steht am Event (AllowPayPal, PayPalRecipientId).
// Zahlungen kommen über einen paypal.me-Link mit vorausgefülltem Betrag; als bezahlt markiert die Orga weiter von Hand.
public class PayPalRecipient
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    // Nur der Name hinter https://paypal.me/ — normalisiert über PayPalMe.Normalize
    public string PayPalMeName { get; set; } = "";
    public int SortOrder { get; set; }
}

public static partial class PayPalMe
{
    // Erlaubt sind Buchstaben, Ziffern, Punkt, Bindestrich und Unterstrich — damit bleibt der Name ohne Kodierung im Link.
    [GeneratedRegex("^[A-Za-z0-9._-]{1,40}$")]
    private static partial Regex NamePattern();

    // Name oder Link (paypal.me/name, https://www.paypal.me/name/10EUR, paypal.com/paypalme/name, @name) -> Name; null = ungültig
    public static string? Normalize(string? input)
    {
        var s = input?.Trim() ?? "";
        if (s.Length == 0) return null;
        s = Regex.Replace(s, "^[a-z]+://", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "^www\\.", "", RegexOptions.IgnoreCase);
        if (s.StartsWith("paypal.me/", StringComparison.OrdinalIgnoreCase)) s = s["paypal.me/".Length..];
        else if (s.StartsWith("paypal.com/paypalme/", StringComparison.OrdinalIgnoreCase)) s = s["paypal.com/paypalme/".Length..];
        else if (s.Contains('/')) return null;
        s = s.TrimStart('@').Split('/', '?', '#')[0];
        return NamePattern().IsMatch(s) ? s : null;
    }

    public static string Url(string name) => $"https://paypal.me/{name}";

    // Link mit vorausgefülltem Betrag: https://paypal.me/<name>/<betrag>EUR, Punkt als Dezimaltrenner, zwei Nachkommastellen
    public static string Url(string name, decimal amount) =>
        $"https://paypal.me/{name}/{amount.ToString("0.00", CultureInfo.InvariantCulture)}EUR";
}
