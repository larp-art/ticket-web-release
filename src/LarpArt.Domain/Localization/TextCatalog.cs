using System.Collections.Frozen;
using System.Reflection;
using System.Text.Json;

namespace LarpArt.Localization;

/// <summary>
/// Alle Texte des Servers (Meldungen, E-Mails, Exporte, Dokumente) je Sprache.
/// Mitgeliefert: eingebettete Dateien Localization/Texts/{sprache}/{bereich}.json. Der Dateiname ist der erste Teil des
/// Schlüssels: "greeting" in mail.json heißt "mail.greeting"; geschachtelte Objekte ergeben weitere Punkte.
/// Darüber liegen die angepassten Texte der Instanz (Tabelle TextOverrides, Einstellungen → Texte) und das Wörterbuch für
/// selbst gepflegte Inhalte (Tabelle ContentTranslations: Ticketarten, Feldnamen, Vorlagen …).
/// </summary>
public static class TextCatalog
{
    static readonly Lazy<FrozenDictionary<string, FrozenDictionary<string, string>>> builtIn = new(LoadBuiltIn);

    static volatile FrozenDictionary<string, FrozenDictionary<string, string>> overrides =
        FrozenDictionary<string, FrozenDictionary<string, string>>.Empty;

    static volatile FrozenDictionary<string, FrozenDictionary<string, string>> content =
        FrozenDictionary<string, FrozenDictionary<string, string>>.Empty;

    /// <summary>Mitgelieferte Texte einer Sprache (ohne Anpassungen). Leer für eigene Sprachen.</summary>
    public static IReadOnlyDictionary<string, string> BuiltIn(string language) =>
        builtIn.Value.TryGetValue(language, out var texts) ? texts : FrozenDictionary<string, string>.Empty;

    /// <summary>Alle Schlüssel, sortiert. Maßgeblich ist Deutsch: Jeder Text muss dort stehen.</summary>
    public static IReadOnlyList<string> Keys => keys.Value;
    static readonly Lazy<IReadOnlyList<string>> keys = new(() => BuiltIn(Languages.German).Keys.Order(StringComparer.Ordinal).ToList());

    /// <summary>
    /// Der Text in der Sprache: erst die Anpassung, dann der mitgelieferte Text, dann dasselbe in den Rückfallsprachen.
    /// null, wenn es den Schlüssel nirgends gibt.
    /// </summary>
    public static string? Find(string language, string key)
    {
        var lang = Languages.Get(language);
        if (Lookup(lang.Code, key) is { } own) return own;
        foreach (var fallback in lang.Fallbacks)
            if (Lookup(fallback, key) is { } text) return text;
        return lang.Code == Languages.German ? null : Lookup(Languages.German, key);
    }

    static string? Lookup(string language, string key)
    {
        if (overrides.TryGetValue(language, out var changed) && changed.TryGetValue(key, out var text)) return text;
        return builtIn.Value.TryGetValue(language, out var texts) && texts.TryGetValue(key, out text) ? text : null;
    }

    /// <summary>Angepasste Texte der Instanz, Sprache → Schlüssel → Text. Ersetzt den bisherigen Stand.</summary>
    public static void SetOverrides(IEnumerable<(string Language, string Key, string Value)> entries) =>
        overrides = Freeze(entries);

    /// <summary>Übersetzungen selbst gepflegter Inhalte, Sprache → Ausgangstext → Übersetzung. Ersetzt den bisherigen Stand.</summary>
    public static void SetContent(IEnumerable<(string Language, string Source, string Value)> entries) =>
        content = Freeze(entries.Select(e => (e.Language, ContentKey(e.Source), e.Value)));

    /// <summary>
    /// Übersetzung eines selbst gepflegten Inhalts (Ticketart, Feldname, Vorlagentext …). Ohne Übersetzung, auch in den
    /// Rückfallsprachen, der Ausgangstext selbst.
    /// </summary>
    public static string Content(string language, string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return source ?? "";
        var key = ContentKey(source);
        var lang = Languages.Get(language);
        if (content.TryGetValue(lang.Code, out var own) && own.TryGetValue(key, out var text)) return text;
        foreach (var fallback in lang.Fallbacks)
            if (content.TryGetValue(fallback, out var other) && other.TryGetValue(key, out text)) return text;
        return source;
    }

    /// <summary>Wie ein Ausgangstext im Wörterbuch gesucht wird: ohne Leerraum am Rand, Zeilenenden einheitlich.</summary>
    public static string ContentKey(string source) => source.Trim().Replace("\r\n", "\n");

    static FrozenDictionary<string, FrozenDictionary<string, string>> Freeze(IEnumerable<(string Language, string Key, string Value)> entries) =>
        entries.Where(e => !string.IsNullOrEmpty(e.Value))
            .GroupBy(e => e.Language)
            .ToFrozenDictionary(g => g.Key, g => g.GroupBy(e => e.Key).ToFrozenDictionary(k => k.Key, k => k.Last().Value, StringComparer.Ordinal));

    static FrozenDictionary<string, FrozenDictionary<string, string>> LoadBuiltIn()
    {
        const string marker = ".Localization.Texts.";
        var assembly = typeof(TextCatalog).Assembly;
        var byLanguage = new Dictionary<string, Dictionary<string, string>>();
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var at = resource.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0 || !resource.EndsWith(".json", StringComparison.Ordinal)) continue;
            // "{sprache}.{bereich}.json"; MSBuild macht aus dem Ordner "pt-br" den Namensteil "pt_br"
            var parts = resource[(at + marker.Length)..^".json".Length].Split('.', 2);
            if (parts.Length != 2) continue;
            var language = parts[0].Replace('_', '-').ToLowerInvariant();
            if (!byLanguage.TryGetValue(language, out var texts)) byLanguage[language] = texts = new(StringComparer.Ordinal);
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            Flatten(parts[1], doc.RootElement, texts, resource);
        }
        return byLanguage.ToFrozenDictionary(l => l.Key, l => l.Value.ToFrozenDictionary(StringComparer.Ordinal));
    }

    static void Flatten(string prefix, JsonElement element, Dictionary<string, string> into, string resource)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    Flatten($"{prefix}.{property.Name}", property.Value, into, resource);
                break;
            case JsonValueKind.String:
                into[prefix] = element.GetString()!;
                break;
            default:
                throw new InvalidOperationException($"{resource}: \"{prefix}\" must be a string or an object.");
        }
    }

    // Für Tests: die eingebetteten Dateien gehören zu dieser Assembly
    internal static Assembly Assembly => typeof(TextCatalog).Assembly;
}
