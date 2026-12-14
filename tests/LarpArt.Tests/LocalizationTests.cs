using System.Text.RegularExpressions;
using LarpArt.Localization;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Sprachumschaltung und Textkatalog (L, TextCatalog, Languages).</summary>
public class LocalizationTests
{
    [Fact]
    public void Ohne_Angabe_gilt_die_Standardsprache()
    {
        Assert.Equal("de", L.Language);
        Assert.Equal("Ja", L.T("format.yes"));
    }

    [Fact]
    public void Use_stellt_die_Sprache_um_und_wieder_zurueck()
    {
        using (L.Use("en"))
        {
            Assert.Equal("en", L.Language);
            Assert.Equal("Yes", L.T("format.yes"));
            using (L.Use("de")) Assert.Equal("Ja", L.T("format.yes"));
            Assert.Equal("Yes", L.T("format.yes"));
        }
        Assert.Equal("Ja", L.T("format.yes"));
    }

    [Fact]
    public async Task Die_Sprache_gilt_ueber_await_hinweg_und_nur_im_eigenen_Ablauf()
    {
        async Task<string> Inner()
        {
            using (L.Use("en"))
            {
                await Task.Yield();
                return L.T("format.yes");
            }
        }
        var other = Task.Run(() => L.T("format.yes"));
        Assert.Equal("Yes", await Inner());
        Assert.Equal("Ja", await other);
        Assert.Equal("Ja", L.T("format.yes"));
    }

    [Theory]
    [InlineData("en-US", "en")]
    [InlineData("EN", "en")]
    [InlineData("de_AT", "de")]
    [InlineData("xx", "de")]
    [InlineData("", "de")]
    [InlineData(null, "de")]
    public void Normalize_kennt_Regionen_und_faellt_auf_die_Standardsprache_zurueck(string? code, string expected) =>
        Assert.Equal(expected, Languages.Normalize(code));

    [Fact]
    public void Platzhalter_werden_ersetzt_und_unbekannte_bleiben_stehen()
    {
        Assert.Equal("12,50 €", L.T("format.money", ("amount", "12,50")));
        Assert.Equal("{{amount}} €", L.T("format.money", ("other", 1)));
    }

    [Fact]
    public void Fehlender_Schluessel_ergibt_den_Schluessel() =>
        Assert.Equal("gibt.es.nicht", L.T("gibt.es.nicht"));

    [Fact]
    public void Betraege_und_Daten_richten_sich_nach_der_Sprache()
    {
        var day = new DateTime(2026, 12, 31, 18, 30, 0);
        Assert.Equal("1234,50 €", L.Money(1234.5m));
        Assert.Equal("31.12.2026", L.Date(day));
        Assert.Equal("31.12.2026 18:30", L.DateAndTime(day));
        using (L.Use("en"))
        {
            Assert.Equal("1234.50 €", L.Money(1234.5m));
            Assert.Equal("31 Dec 2026", L.Date(day));
        }
    }

    [Theory]
    [InlineData("de", 1, "one")]
    [InlineData("de", 0, "other")]
    [InlineData("en", 2, "other")]
    [InlineData("pl", 3, "few")]
    [InlineData("pl", 5, "many")]
    [InlineData("pl", 22, "few")]
    [InlineData("fr", 0, "one")]
    public void Mehrzahlformen(string language, long count, string form) =>
        Assert.Equal(form, PluralRules.Form(language, count));

    [Fact]
    public void Inhalte_ohne_Uebersetzung_bleiben_wie_sie_sind()
    {
        using (L.Use("en")) Assert.Equal("Ein völlig unbekannter Inhalt", L.Content("Ein völlig unbekannter Inhalt"));
    }
}

/// <summary>
/// Wächter über die Textdateien (src/LarpArt.Domain/Localization/Texts). Schlagen sie an, fehlt eine Übersetzung, ein
/// Platzhalter passt nicht oder im Code steht ein Text, der in die Textdateien gehört.
/// </summary>
public class TextCatalogGuardTests
{
    static readonly Regex Placeholder = new(@"\{\{\s*([^}\s]+)\s*\}\}", RegexOptions.Compiled);

    static SortedSet<string> Placeholders(string text) => new(Placeholder.Matches(text).Select(m => m.Groups[1].Value));

    [Fact]
    public void Jede_mitgelieferte_Sprache_hat_alle_Texte()
    {
        var german = TextCatalog.BuiltIn(Languages.German);
        Assert.NotEmpty(german);
        foreach (var language in Languages.BuiltIn.Where(l => l.Code != Languages.German))
        {
            var texts = TextCatalog.BuiltIn(language.Code);
            var missing = german.Keys.Except(texts.Keys).Order().ToList();
            var extra = texts.Keys.Except(german.Keys).Order().ToList();
            Assert.True(missing.Count == 0, $"{language.Code}: fehlende Texte ({missing.Count}): {string.Join(", ", missing.Take(40))}");
            Assert.True(extra.Count == 0, $"{language.Code}: Texte ohne deutsches Gegenstück ({extra.Count}): {string.Join(", ", extra.Take(40))}");
        }
    }

    [Fact]
    public void Platzhalter_sind_in_allen_Sprachen_dieselben()
    {
        var german = TextCatalog.BuiltIn(Languages.German);
        var wrong = new List<string>();
        foreach (var language in Languages.BuiltIn.Where(l => l.Code != Languages.German))
            foreach (var (key, text) in TextCatalog.BuiltIn(language.Code))
                if (german.TryGetValue(key, out var source) && !Placeholders(source).SetEquals(Placeholders(text)))
                    wrong.Add($"{language.Code}:{key} [{string.Join(",", Placeholders(source))}] ≠ [{string.Join(",", Placeholders(text))}]");
        Assert.True(wrong.Count == 0, "Platzhalter weichen ab:\n" + string.Join("\n", wrong.Take(40)));
    }

    [Fact]
    public void Kein_Text_ist_leer()
    {
        var empty = Languages.BuiltIn.SelectMany(l => TextCatalog.BuiltIn(l.Code).Where(t => string.IsNullOrWhiteSpace(t.Value)).Select(t => $"{l.Code}:{t.Key}")).ToList();
        Assert.True(empty.Count == 0, "Leere Texte: " + string.Join(", ", empty.Take(40)));
    }

    // ── Quelltext ──

    // Nur vollständige Schlüssel: "a.b" gefolgt von , oder ) – nicht "a.b." + variable
    static readonly Regex KeyUse = new(@"\bL\.(?:T|Plural|Has)\(\s*""([^""\\]+)""\s*[,)]|\bL\.In\([^,()]+,\s*""([^""\\]+)""\s*[,)]", RegexOptions.Compiled);
    static readonly Regex PluralUse = new(@"\bL\.Plural\(\s*""([^""\\]+)""", RegexOptions.Compiled);

    [Fact]
    public void Jeder_im_Code_verwendete_Schluessel_steht_in_den_Textdateien()
    {
        var german = TextCatalog.BuiltIn(Languages.German);
        var missing = new SortedSet<string>();
        foreach (var file in SourceFiles.All())
        {
            // Kommentarzeilen zählen nicht (Beispiele in der Beschreibung von L)
            var code = string.Join('\n', File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//")));
            var plural = PluralUse.Matches(code).Select(m => m.Groups[1].Value).ToHashSet();
            foreach (Match match in KeyUse.Matches(code))
            {
                var key = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                var known = german.ContainsKey(key) || plural.Contains(key) && german.ContainsKey(key + "_other");
                if (!known) missing.Add($"{key} ({Path.GetFileName(file)})");
            }
        }
        Assert.True(missing.Count == 0, $"Schlüssel ohne Text ({missing.Count}):\n" + string.Join("\n", missing.Take(60)));
    }

    static readonly Regex KeyLike = new(@"""([a-z][A-Za-z]*(?:\.[A-Za-z0-9_]+)+)\.?""", RegexOptions.Compiled);

    /// <summary>
    /// Fängt auch Schlüssel, die nicht direkt in L.T("…") stehen (Auswahl per Bedingung, als Parameter weitergereicht): Jede
    /// Zeichenkette, die wie ein Schlüssel eines Textbereichs aussieht, muss ein Text sein – oder der Anfang von Texten
    /// ("checkin.status." + status) bzw. die Grundform einer Mehrzahl.
    /// </summary>
    [Fact]
    public void Alles_was_wie_ein_Schluessel_aussieht_ist_einer()
    {
        var german = TextCatalog.BuiltIn(Languages.German);
        var areas = german.Keys.Select(k => k[..k.IndexOf('.')]).ToHashSet();
        var unknown = new SortedSet<string>();
        // Dateien mit eigenen Bezeichnern derselben Form: Andockpunkte der Addons, Fundstellen der Inhalte, Zähler der
        // Telemetrie, Dateiendung des Finanzexports
        string[] otherIdentifiers = ["AddonManifest.cs", "ContentSources.cs", "TelemetryRecorder.cs", "OrgaFinanceController.cs"];
        foreach (var file in SourceFiles.All().Where(f => !otherIdentifiers.Contains(Path.GetFileName(f))))
            foreach (var line in File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//")))
                foreach (Match match in KeyLike.Matches(line))
                {
                    var key = match.Groups[1].Value;
                    if (!areas.Contains(key[..key.IndexOf('.')])) continue;
                    var known = german.ContainsKey(key) || german.ContainsKey(key + "_other")
                        || german.Keys.Any(k => k.StartsWith(key + ".", StringComparison.Ordinal));
                    if (!known) unknown.Add($"{key} ({Path.GetFileName(file)})");
                }
        Assert.True(unknown.Count == 0, $"Sieht aus wie ein Textschlüssel, gibt es aber nicht ({unknown.Count}):\n" + string.Join('\n', unknown.Take(60)));
    }

    [Fact]
    public void Im_Code_steht_kein_deutscher_Text()
    {
        var found = SourceFiles.All().SelectMany(GermanLiterals.In).ToList();
        Assert.True(found.Count == 0,
            $"{found.Count} Texte im Code, die in die Textdateien gehören (L.T) – oder, falls kein Text für Menschen, in GermanLiterals.Allowed:\n"
            + string.Join("\n", found.Take(80)));
    }
}

static class SourceFiles
{
    public static string? Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "LarpArt.slnx"))) return dir.FullName;
        return null;
    }

    /// <summary>Alle C#-Dateien unter src, ohne Migrationen, Brücke und Build-Ordner. Leer, wenn der Quelltext nicht da ist.</summary>
    public static IEnumerable<string> All()
    {
        var root = Root();
        if (root == null) return [];
        return Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f.Replace('\\', '/'), "/(bin|obj|Migrations|TicketsBridge)/"));
    }
}

/// <summary>
/// Findet Zeichenketten mit deutschen Umlauten im Code: grober, aber verlässlicher Anzeiger für Text, der nicht übersetzbar ist.
/// Kommentare und Protokollzeilen (logger.Log…, für den Betrieb) zählen nicht.
/// </summary>
static class GermanLiterals
{
    /// <summary>Ausnahmen: Datei (Name) → Teiltexte, die bleiben dürfen, mit Grund.</summary>
    public static readonly Dictionary<string, string[]> Allowed = new()
    {
        // Fehler beim Start für den Betrieb (Konfiguration), kein Text der Oberfläche
        ["Program.cs"] = ["Setze einen starken"],
        // Grund eines Neustarts: steht nur im Protokoll
        ["AddonPackagesController.cs"] = ["im Admin-Bereich ausgelöst von"],
        ["SystemController.cs"] = ["im Admin-Bereich ausgelöst von"],
        ["AddonUpdates.cs"] = ["nächtlicher Neustart", "Neustart sofort"],
        // Warnungen zur addon.json für Addon-Entwickler: stehen nur im Protokoll
        ["AddonManifest.cs"] = ["ist kein gültiges JSON", "gehört zu", "Einträge in 'dock'", "Ungültige id"],
        // Umlaute für den Namens- und Adressvergleich ersetzen: Zeichen, keine Texte
        ["BlacklistMatcher.cs"] = ["\"ä\"", "\"ö\"", "\"ü\"", "\"ß\""],
        ["LocationHubPull.cs"] = ["\"ä\"", "\"ö\"", "\"ü\"", "\"ß\""],
        // Ausnahme, die nur intern gefangen wird
        ["Totp.cs"] = ["Kein gültiges Base32."],
    };

    static readonly Regex Literal = new(@"""(?:[^""\\\r\n]|\\.)*""", RegexOptions.Compiled);
    static readonly Regex Umlaut = new("[äöüÄÖÜß]", RegexOptions.Compiled);
    static readonly Regex LogCall = new(@"\b[Ll]og(?:ger)?\w*\??\.(?:Log\w+|Begin\w+)\(|\bConsole\.\w+\(", RegexOptions.Compiled);

    public static IEnumerable<string> In(string file)
    {
        var name = Path.GetFileName(file);
        Allowed.TryGetValue(name, out var allowed);
        var lines = File.ReadAllLines(file);
        var inLog = false;
        var inBlockComment = false;
        var inRawText = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (inBlockComment) { if (trimmed.Contains("*/")) inBlockComment = false; continue; }
            if (trimmed.StartsWith("/*")) { inBlockComment = !trimmed.Contains("*/"); continue; }
            if (trimmed.StartsWith("//") || trimmed.StartsWith("///") || trimmed.StartsWith('*')) continue;
            // Protokollzeile, auch über mehrere Zeilen: bis zum abschließenden Semikolon
            if (LogCall.IsMatch(line)) inLog = true;
            var skip = inLog;
            if (inLog && trimmed.TrimEnd().EndsWith(';')) inLog = false;
            if (skip) continue;

            var code = Regex.Replace(StripLineComment(line), @"/\*.*?\*/", "");
            // Rohtext ("""…""") über mehrere Zeilen: Anfang und Ende wechseln bei ungerader Anzahl
            var wasRawText = inRawText;
            if (Regex.Matches(code, "\"\"\"").Count % 2 == 1) inRawText = !inRawText;
            foreach (Match match in Literal.Matches(code))
            {
                if (!Umlaut.IsMatch(match.Value)) continue;
                if (allowed != null && allowed.Any(a => match.Value.Contains(a))) continue;
                yield return $"{name}:{i + 1} {match.Value}";
            }
            // Zeile mitten im Rohtext (dort steht Text auch außerhalb von Anführungszeichen, z. B. zwischen HTML-Tags)
            if (wasRawText && inRawText && Umlaut.IsMatch(code) && !(allowed != null && allowed.Any(a => code.Contains(a))))
                yield return $"{name}:{i + 1} {code.Trim()}";
        }
    }

    static string StripLineComment(string line)
    {
        var inString = false;
        for (var i = 0; i < line.Length - 1; i++)
        {
            if (line[i] == '"' && (i == 0 || line[i - 1] != '\\')) inString = !inString;
            if (!inString && line[i] == '/' && line[i + 1] == '/') return line[..i];
        }
        return line;
    }
}
