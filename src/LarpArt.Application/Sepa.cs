using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpArt.Application;

/// <summary>
/// SEPA-Zeichensatz (EPC, Latin Character Set) für Kontoinhaber und Verwendungszweck: a–z A–Z 0–9 / - ? : ( ) . , ' + und
/// Leerzeichen. Viele Banking-Apps lehnen andere Zeichen ab oder ersetzen sie selbst. Eingaben werden beim Speichern geprüft
/// (<see cref="InvalidChars"/>), was trotzdem ankommt (Namen der Teilnehmer, Titel der Veranstaltung, ältere Einstellungen),
/// wird beim Einsetzen bereinigt (<see cref="Clean"/>), in Mail, auf „Meine Buchung“, in der Rechnung und im QR-Code gleich.
/// </summary>
public static partial class Sepa
{
    /// <summary>Erlaubte Zeichen zum Anzeigen, ohne Buchstaben und Ziffern.</summary>
    public const string AllowedSpecial = "/ - ? : ( ) . , ' +";

    public static bool IsAllowed(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '/' or '-' or '?' or ':' or '(' or ')' or '.' or ',' or '\'' or '+' or ' ';

    /// <summary>
    /// Umlaute und ß werden umschrieben (ä → ae, ß → ss), Akzente fallen weg (é → e), einige Zeichen bekommen einen Ersatz
    /// (&amp; → +, – → -, typografische Anführungszeichen → '), alles andere wird zum Leerzeichen. Zeilenumbrüche und mehrfache
    /// Leerzeichen werden zu einem Leerzeichen.
    /// </summary>
    public static string Clean(string? value) => Collapse(Map(value)).Trim();

    // Zeichen für Zeichen ersetzen, Leerzeichen bleiben, wie sie entstehen
    static string Map(string? value)
    {
        var sb = new StringBuilder();
        foreach (var c in value ?? "") sb.Append(IsAllowed(c) ? c.ToString() : Replacement(c));
        return sb.ToString();
    }

    static string Collapse(string value) => MultiSpace().Replace(value, " ");

    /// <summary>
    /// Zeichen, die nicht erlaubt sind, je einmal in der Reihenfolge des Auftretens (Leerraum wie Tab zählt nicht, er wird zum
    /// Leerzeichen). Mit <paramref name="ignorePlaceholders"/> bleiben Platzhalter wie {{vorname}} außen vor: Was sie einsetzen,
    /// bereinigt <see cref="Clean"/> beim Versand.
    /// </summary>
    public static IReadOnlyList<string> InvalidChars(string? value, bool ignorePlaceholders = false)
    {
        var text = value ?? "";
        if (ignorePlaceholders) text = Placeholder().Replace(text, " ");
        var result = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var element = e.GetTextElement();
            if (element.Length == 1 && (IsAllowed(element[0]) || char.IsWhiteSpace(element[0]))) continue;
            if (!result.Contains(element)) result.Add(element);
        }
        return result;
    }

    /// <summary>Text mit bereinigten Zeichen, Platzhalter bleiben stehen (für „Zeichen ersetzen“ in Vorlagen).</summary>
    public static string CleanTemplate(string? value) =>
        Collapse(string.Join("", Placeholder().Split(value ?? "").Select((part, i) => i % 2 == 1 ? part : Map(part)))).Trim();

    static string Replacement(char c)
    {
        var replacement = c switch
        {
            'ä' => "ae", 'ö' => "oe", 'ü' => "ue", 'Ä' => "Ae", 'Ö' => "Oe", 'Ü' => "Ue", 'ß' => "ss", 'ẞ' => "SS",
            'æ' => "ae", 'Æ' => "Ae", 'œ' => "oe", 'Œ' => "Oe", 'ø' => "o", 'Ø' => "O", 'đ' => "d", 'Đ' => "D", 'ł' => "l", 'Ł' => "L",
            '&' => "+", '_' or '–' or '—' or '‐' or '‑' or '−' => "-",
            '‘' or '’' or '‚' or '´' or '`' or '"' or '„' or '“' or '”' or '«' or '»' or '‹' or '›' => "'",
            _ => null,
        };
        if (replacement != null) return replacement;
        // Emojis u. Ä. bestehen aus zwei Hälften, die sich nicht einzeln normalisieren lassen
        if (char.IsSurrogate(c)) return " ";
        // Buchstabe mit Akzent: Grundbuchstabe, wenn er im Zeichensatz liegt
        var basic = c.ToString().Normalize(NormalizationForm.FormD)
            .Where(d => CharUnicodeInfo.GetUnicodeCategory(d) != UnicodeCategory.NonSpacingMark).ToArray();
        return basic.Length > 0 && basic.All(IsAllowed) ? new string(basic) : " ";
    }

    [GeneratedRegex(" {2,}")]
    private static partial Regex MultiSpace();

    [GeneratedRegex(@"(\{\{[a-z]+\}\})")]
    private static partial Regex Placeholder();
}
