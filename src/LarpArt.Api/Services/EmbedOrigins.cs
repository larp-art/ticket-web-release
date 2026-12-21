using System.Text.RegularExpressions;

namespace LarpArt.Api.Services;

/// <summary>
/// Fremde Seiten, die diese Instanz per &lt;iframe&gt; einbinden dürfen (Konfiguration → Webseite, SiteSettings.EmbedFrameAncestors).
/// Der interne nginx fragt die Liste bei der API ab und setzt sie in die CSP-Angabe frame-ancestors (nginx.conf.template).
/// Weil der Wert in einem Antwort-Header landet, gilt nur eine enge Schreibweise: https://, Hostname, wahlweise ein Port und
/// ein "*." für alle Unterdomains. Alles andere (Pfade, Anführungszeichen, Semikolon, ein bloßes "*") wird abgelehnt, beim
/// Speichern und noch einmal beim Ausliefern.
/// </summary>
public static partial class EmbedOrigins
{
    public const int MaxEntries = 20;

    [GeneratedRegex(@"^https://(\*\.)?([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}(:[0-9]{1,5})?$")]
    private static partial Regex Origin();

    /// <summary>Bringt eine Eingabe in die gespeicherte Form (klein, ohne Pfad und Schrägstrich am Ende). null = ungültig.</summary>
    public static string? Normalize(string? input)
    {
        var value = input?.Trim().ToLowerInvariant() ?? "";
        // Aus der Adresszeile kopiert: Pfad, Abfrage und Anker weglassen
        if (value.StartsWith("https://"))
        {
            var end = value.IndexOfAny(['/', '?', '#'], "https://".Length);
            if (end >= 0) value = value[..end];
        }
        return Origin().IsMatch(value) ? value : null;
    }

    /// <summary>Gespeicherte Liste (durch Leerzeichen getrennt) als Einträge; Ungültiges fällt weg.</summary>
    public static List<string> Parse(string? stored) =>
        (stored ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(o => Origin().IsMatch(o)).Distinct().Take(MaxEntries).ToList();
}
