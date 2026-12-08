using System.Globalization;

namespace LarpArt.Localization;

/// <summary>Eine Sprache der Instanz. Fallbacks: wo ein Text gesucht wird, wenn er in dieser Sprache fehlt.</summary>
public sealed record Language(string Code, string Name, bool BuiltIn, IReadOnlyList<string> Fallbacks)
{
    public CultureInfo Culture { get; } = Languages.CultureOf(Code);
}

/// <summary>
/// Die Sprachen der Instanz. Deutsch und Englisch sind mitgeliefert (Textdateien unter Localization/Texts). Weitere Sprachen
/// legt ein Admin in den Einstellungen an (SiteSettings.LanguagesJson); ihre Texte kommen aus den angepassten Texten
/// (TextOverride), und was dort fehlt, steht in der Sprache auf Englisch, sonst auf Deutsch.
/// Eine neue mitgelieferte Sprache: hier eintragen und ihre Dateien unter Localization/Texts/{code}/ ablegen.
/// </summary>
public static class Languages
{
    public const string German = "de", English = "en";

    public static readonly IReadOnlyList<Language> BuiltIn =
    [
        new(German, "Deutsch", true, []),
        new(English, "English", true, [German]),
    ];

    sealed record State(string Default, IReadOnlyList<Language> Active, Dictionary<string, Language> ByCode);

    static volatile State state = Build(German, [], []);

    /// <summary>Sprache, wenn nichts gewählt ist: Besucher ohne Auswahl, Hintergrunddienste, Programme ohne Sprachangabe.</summary>
    public static string Default => state.Default;

    /// <summary>Alle angebotenen Sprachen, die Standardsprache zuerst.</summary>
    public static IReadOnlyList<Language> Active => state.Active;

    public static bool IsActive(string? code) => code != null && state.ByCode.ContainsKey(code);

    public static Language Get(string? code) =>
        code != null && state.ByCode.TryGetValue(code, out var language) ? language : state.ByCode[state.Default];

    /// <summary>"en-US", "EN" → "en". Unbekannt, abgeschaltet oder leer → fallback, sonst die Standardsprache.</summary>
    public static string Normalize(string? code, string? fallback = null)
    {
        var s = state;
        if (!string.IsNullOrWhiteSpace(code))
        {
            var c = code.Trim().ToLowerInvariant();
            if (s.ByCode.ContainsKey(c)) return c;
            var cut = c.IndexOfAny(['-', '_']);
            if (cut > 0 && s.ByCode.ContainsKey(c[..cut])) return c[..cut];
        }
        return fallback != null && s.ByCode.ContainsKey(fallback) ? fallback : s.Default;
    }

    /// <summary>Gültiger Sprachcode für eine eigene Sprache: zwei oder drei Buchstaben, optional mit Region ("pt-br").</summary>
    public static bool IsValidCode(string? code) =>
        code != null && System.Text.RegularExpressions.Regex.IsMatch(code, "^[a-z]{2,3}(-[a-z0-9]{2,8})?$");

    /// <summary>
    /// Stellt die Sprachen der Instanz ein. extra: eigene Sprachen (Code, Name). disabled: abgeschaltete Codes; die
    /// Standardsprache bleibt immer an. Ein unbekannter defaultCode ergibt Deutsch.
    /// </summary>
    public static void Configure(string? defaultCode, IEnumerable<(string Code, string Name)> extra, IEnumerable<string> disabled) =>
        state = Build(defaultCode, extra, disabled);

    static State Build(string? defaultCode, IEnumerable<(string Code, string Name)> extra, IEnumerable<string> disabled)
    {
        var all = BuiltIn.ToList();
        foreach (var (code, name) in extra)
        {
            var c = code.Trim().ToLowerInvariant();
            if (!IsValidCode(c) || all.Any(l => l.Code == c)) continue;
            all.Add(new Language(c, string.IsNullOrWhiteSpace(name) ? c : name.Trim(), false, [English, German]));
        }
        var def = all.FirstOrDefault(l => l.Code == defaultCode?.Trim().ToLowerInvariant())?.Code ?? German;
        var off = disabled.Select(d => d.Trim().ToLowerInvariant()).Where(d => d != def).ToHashSet();
        var active = all.Where(l => !off.Contains(l.Code)).OrderBy(l => l.Code == def ? 0 : 1).ToList();
        return new State(def, active, active.ToDictionary(l => l.Code));
    }

    internal static CultureInfo CultureOf(string code)
    {
        // Englisch mit britischer Schreibweise (Tag vor Monat, 24 Stunden), passend zu Veranstaltungen in Europa
        var name = code switch { German => "de-DE", English => "en-GB", _ => code };
        try { return CultureInfo.GetCultureInfo(name); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }
}
