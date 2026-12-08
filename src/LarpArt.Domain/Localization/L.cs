using System.Globalization;
using System.Text;

namespace LarpArt.Localization;

/// <summary>
/// Texte in der Sprache des Aufrufs. Die Sprache setzt je Anfrage die RequestLanguageMiddleware (Kopfzeile X-Language der
/// Oberfläche); ohne Anfrage (Hintergrunddienste, Tests) gilt die Standardsprache der Instanz. Für eine Nachricht an
/// jemanden mit eigener Sprache: <c>using (L.Use(registration.Language)) { … }</c>.
///
/// <code>
/// L.T("registration.notFound")
/// L.T("price.stageUntil", ("date", L.Date(stage.EndsOn)))      // Text: "bei Zahlung bis {{date}}"
/// L.Plural("hub.rooms", count)                                  // Texte: "hub.rooms_one", "hub.rooms_other", mit {{count}}
/// L.Content(ticketType.Name)                                    // selbst gepflegter Inhalt, übersetzt falls vorhanden
/// </code>
/// Kein Text im Code: Jeder Text steht in Localization/Texts/{sprache}/{bereich}.json (siehe TextCatalog).
/// </summary>
public static class L
{
    static readonly AsyncLocal<string?> current = new();

    /// <summary>Die Sprache des laufenden Aufrufs.</summary>
    public static string Language => current.Value is { } code && Languages.IsActive(code) ? code : Languages.Default;

    public static CultureInfo Culture => Languages.Get(Language).Culture;

    /// <summary>Stellt die Sprache bis zum Dispose um. Unbekannte oder leere Sprache = Standardsprache.</summary>
    public static IDisposable Use(string? language)
    {
        var before = current.Value;
        current.Value = Languages.Normalize(language);
        return new Reset(before);
    }

    sealed class Reset(string? before) : IDisposable
    {
        public void Dispose() => current.Value = before;
    }

    static readonly AsyncLocal<TextTrace?> trace = new();

    /// <summary>
    /// Merkt sich bis zum Dispose jeden verwendeten Text (Schlüssel in der Reihenfolge des ersten Gebrauchs). Mit
    /// <paramref name="showKeys"/> liefert T statt des Textes den Schlüssel. Für die E-Mail-Vorschau: welche Textbausteine
    /// stecken in dieser Mail, und wo stehen sie. Schlüssel mit einem der <paramref name="ignore"/>-Anfänge bleiben außen vor.
    /// </summary>
    public static TextTrace Trace(bool showKeys, params string[] ignore)
    {
        var before = trace.Value;
        var started = new TextTrace(showKeys, ignore, () => trace.Value = before);
        trace.Value = started;
        return started;
    }

    /// <summary>Text zum Schlüssel in der laufenden Sprache, Platzhalter {{name}} ersetzt. Fehlt der Schlüssel, der Schlüssel selbst.</summary>
    public static string T(string key, params ReadOnlySpan<(string Name, object? Value)> args) => Format(Language, key, args);

    /// <summary>Wie T, in einer bestimmten Sprache.</summary>
    public static string In(string? language, string key, params ReadOnlySpan<(string Name, object? Value)> args) =>
        Format(Languages.Normalize(language), key, args);

    /// <summary>
    /// Text mit Einzahl und Mehrzahl: sucht "{key}_{form}" (one, other; je nach Sprache auch zero, two, few, many), sonst
    /// "{key}_other", sonst "{key}". {{count}} ist immer gesetzt.
    /// </summary>
    public static string Plural(string key, long count, params ReadOnlySpan<(string Name, object? Value)> args)
    {
        var language = Language;
        var form = PluralRules.Form(language, count);
        var found = TextCatalog.Find(language, $"{key}_{form}") != null ? $"{key}_{form}"
            : TextCatalog.Find(language, $"{key}_other") != null ? $"{key}_other" : key;
        Span<(string, object?)> all = new (string, object?)[args.Length + 1];
        args.CopyTo(all);
        all[^1] = ("count", count);
        return Format(language, found, all);
    }

    /// <summary>Gibt es den Text (in der laufenden Sprache oder einer Rückfallsprache)?</summary>
    public static bool Has(string key) => TextCatalog.Find(Language, key) != null;

    /// <summary>Selbst gepflegter Inhalt (Ticketart, Feldname, Vorlagentext) in der laufenden Sprache, sonst unverändert.</summary>
    public static string Content(string? source) => TextCatalog.Content(Language, source);

    // ── Zahlen und Daten in der laufenden Sprache. Die Formate sind selbst Texte (format.*) und damit anpassbar. ──

    /// <summary>Betrag mit zwei Nachkommastellen, ohne Währung: deutsch 1234,50, englisch 1234.50.</summary>
    public static string Amount(decimal value) => value.ToString("0.00", Culture);

    /// <summary>Betrag mit Währung, deutsch "1234,50 €".</summary>
    public static string Money(decimal value) => T("format.money", ("amount", Amount(value)));

    public static string Number(decimal value, string format) => value.ToString(format, Culture);

    /// <summary>Datum, deutsch 31.12.2026.</summary>
    public static string Date(DateTime value) => value.ToString(T("format.date"), Culture);
    public static string Date(DateOnly value) => value.ToString(T("format.date"), Culture);

    /// <summary>Datum mit Uhrzeit, deutsch "31.12.2026 18:30".</summary>
    public static string DateAndTime(DateTime value) => value.ToString(T("format.dateTime"), Culture);

    /// <summary>Uhrzeit, deutsch 18:30.</summary>
    public static string Time(DateTime value) => value.ToString(T("format.time"), Culture);

    static string Format(string language, string key, ReadOnlySpan<(string Name, object? Value)> args)
    {
        var text = TextCatalog.Find(language, key);
        if (text == null) return key;
        if (trace.Value is { } tracing && tracing.Note(key))
        {
            // Schlüssel statt Text. Steckt ein anderer Baustein als Wert darin, steht er in Klammern dahinter.
            var shown = key;
            foreach (var (_, value) in args)
                if (value is string inner && tracing.Shows(inner)) shown += $" ({inner})";
            return shown;
        }
        if (args.Length == 0 || !text.Contains("{{", StringComparison.Ordinal)) return text;

        var culture = Languages.Get(language).Culture;
        var result = new StringBuilder(text.Length + 32);
        var position = 0;
        while (position < text.Length)
        {
            var open = text.IndexOf("{{", position, StringComparison.Ordinal);
            var close = open < 0 ? -1 : text.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0) break;
            result.Append(text, position, open - position);
            var name = text.AsSpan(open + 2, close - open - 2).Trim();
            var known = false;
            foreach (var (argName, value) in args)
            {
                if (!name.SequenceEqual(argName)) continue;
                result.Append(value is IFormattable formattable ? formattable.ToString(null, culture) : value?.ToString());
                known = true;
                break;
            }
            // Unbekannter Platzhalter bleibt stehen (z. B. {{vorname}} in einer Vorlage, die später ersetzt wird)
            if (!known) result.Append(text, open, close + 2 - open);
            position = close + 2;
        }
        return result.Append(text, position, text.Length - position).ToString();
    }
}

/// <summary>Mitschrift der verwendeten Texte, siehe <see cref="L.Trace"/>.</summary>
public sealed class TextTrace(bool showKeys, string[] ignore, Action end) : IDisposable
{
    readonly List<string> keys = [];
    readonly HashSet<string> seen = new(StringComparer.Ordinal);

    /// <summary>Die verwendeten Schlüssel, jeder einmal, in der Reihenfolge des ersten Gebrauchs.</summary>
    public IReadOnlyList<string> Keys => keys;

    /// <summary>Vermerkt den Schlüssel. Wahr, wenn an seiner Stelle der Schlüssel statt des Textes stehen soll.</summary>
    internal bool Note(string key)
    {
        foreach (var prefix in ignore)
            if (key.StartsWith(prefix, StringComparison.Ordinal)) return false;
        if (seen.Add(key)) keys.Add(key);
        return showKeys;
    }

    /// <summary>Ist der Wert selbst ein Baustein, der gerade als Schlüssel (ggf. mit eingeklammerten weiteren) dasteht?</summary>
    internal bool Shows(string value)
    {
        var cut = value.IndexOf(" (", StringComparison.Ordinal);
        return seen.Contains(cut < 0 ? value : value[..cut]);
    }

    public void Dispose() => end();
}

/// <summary>Welche Mehrzahlform eine Sprache für eine Anzahl braucht (CLDR, die gängigen Fälle).</summary>
public static class PluralRules
{
    public static string Form(string language, long count)
    {
        var n = Math.Abs(count);
        var cut = language.IndexOf('-');
        switch (cut > 0 ? language[..cut] : language)
        {
            case "fr" or "pt":
                return n is 0 or 1 ? "one" : "other";
            case "pl":
                if (n == 1) return "one";
                return n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? "few" : "many";
            case "cs" or "sk":
                return n == 1 ? "one" : n is >= 2 and <= 4 ? "few" : "other";
            case "ru" or "uk":
                if (n % 10 == 1 && n % 100 != 11) return "one";
                return n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? "few" : "many";
            case "ja" or "zh" or "ko" or "tr" or "hu":
                return "other";
            default:
                return n == 1 ? "one" : "other";
        }
    }
}

/// <summary>Bezeichnungen, die an mehreren Stellen gebraucht werden.</summary>
public static class Labels
{
    /// <summary>Status einer Anmeldung ("Pending" → "Eingegangen"). Unbekannter Status bleibt, wie er ist.</summary>
    public static string RegistrationStatus(string status) =>
        L.Has("status.registration." + status) ? L.T("status.registration." + status) : status;

    public static string YesNo(bool value) => L.T(value ? "format.yes" : "format.no");
}
