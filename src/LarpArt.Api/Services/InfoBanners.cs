using System.Text;
using System.Text.Json;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>
/// Ein Infobanner der öffentlichen Seite. Position: "belowHeader" (direkt unter dem Titelbanner), "aboveFooter" (zwischen Inhalt
/// und Footer), "footer" (als Kasten im Footer) oder "belowFooter" (unter dem Footer). Stil: "info", "notice" oder "warning".
/// Dauerhaft sichtbar oder nur von StartsAt bis EndsAt (Zeitpunkte mit Zeitzone; gespeichert in UTC). FullWidth: als Streifen
/// über die ganze Breite, der direkt am Titelbanner bzw. Footer andockt, statt als Kasten in Inhaltsbreite (fehlt in früher
/// gespeicherten Listen und gilt dann als false).
/// </summary>
public sealed record InfoBanner(
    string? Id,
    bool IsActive,
    string? Title,
    string? Text,
    string? LinkUrl,
    string? LinkLabel,
    string? Position,
    string? Style,
    bool Permanent,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt,
    bool FullWidth = false);

/// <summary>Was Besucher von einem gerade sichtbaren Banner bekommen.</summary>
public sealed record PublicInfoBanner(string Id, string? Title, string? Text, string? LinkUrl, string? LinkLabel, string Position, string Style,
    bool FullWidth);

/// <summary>Regeln der Infobanner (SiteSettings.InfoBannersJson): Prüfen beim Speichern, Auswahl der gerade sichtbaren.</summary>
public static class InfoBanners
{
    public const int MaxCount = 20, TitleMax = 120, TextMax = 1000, LinkUrlMax = 500, LinkLabelMax = 60;
    public static readonly string[] Positions = ["belowHeader", "aboveFooter", "footer", "belowFooter"];
    public static readonly string[] Styles = ["info", "notice", "warning"];

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Gespeicherte Liste; Unlesbares ergibt eine leere Liste statt eines Fehlers auf jeder Seite.</summary>
    public static List<InfoBanner> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<InfoBanner>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static string? Write(IReadOnlyList<InfoBanner> banners) => banners.Count == 0 ? null : JsonSerializer.Serialize(banners, Json);

    /// <summary>Gerade sichtbar: eingeschaltet und dauerhaft oder im Zeitraum (Beginn eingeschlossen, Ende ausgeschlossen).</summary>
    public static List<PublicInfoBanner> Visible(IEnumerable<InfoBanner> banners, DateTimeOffset now) => banners
        .Where(b => b.IsActive && (b.Permanent || (b.StartsAt <= now && now < b.EndsAt)))
        .Select(b => new PublicInfoBanner(b.Id!, b.Title, b.Text, b.LinkUrl, b.LinkLabel, b.Position!, b.Style!, b.FullWidth))
        .ToList();

    /// <summary>Prüft die Liste aus der Verwaltung. Liefert die bereinigte Liste oder eine Fehlermeldung (mit Nummer des Banners) in der Sprache des Aufrufs.</summary>
    public static (List<InfoBanner>? Banners, string? Error) Validate(IReadOnlyList<InfoBanner>? input)
    {
        input ??= [];
        if (input.Count > MaxCount) return (null, L.T("admin.infoBanners.tooMany", ("max", MaxCount)));
        var result = new List<InfoBanner>(input.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < input.Count; i++)
        {
            var (banner, error) = ValidateOne(input[i]);
            if (error != null) return (null, L.T("admin.infoBanners.bannerError", ("n", i + 1), ("error", error)));
            // Doppelte oder fehlende Kennung (z. B. kopierter Eintrag): neue vergeben
            if (!ids.Add(banner!.Id!)) banner = banner with { Id = Guid.NewGuid().ToString() };
            ids.Add(banner.Id!);
            result.Add(banner);
        }
        return (result, null);
    }

    static (InfoBanner? Banner, string? Error) ValidateOne(InfoBanner b)
    {
        var title = Clean(b.Title, singleLine: true);
        if (title?.Length > TitleMax) return (null, L.T("admin.infoBanners.titleTooLong", ("max", TitleMax)));
        var text = Clean(b.Text, singleLine: false);
        if (text?.Length > TextMax) return (null, L.T("admin.infoBanners.textTooLong", ("max", TextMax)));
        if (title == null && text == null) return (null, L.T("admin.infoBanners.titleOrTextMissing"));

        var linkUrl = Clean(b.LinkUrl, singleLine: true);
        var linkLabel = Clean(b.LinkLabel, singleLine: true);
        if (linkLabel?.Length > LinkLabelMax) return (null, L.T("admin.infoBanners.linkLabelTooLong", ("max", LinkLabelMax)));
        if (linkUrl != null)
        {
            if (linkUrl.Length > LinkUrlMax) return (null, L.T("admin.infoBanners.linkTooLong", ("max", LinkUrlMax)));
            if (SafeLink(linkUrl) is not { } safe) return (null, L.T("admin.infoBanners.linkInvalid"));
            linkUrl = safe;
        }
        else if (linkLabel != null) return (null, L.T("admin.infoBanners.linkMissing"));

        if (!Positions.Contains(b.Position)) return (null, L.T("admin.infoBanners.positionInvalid"));
        if (!Styles.Contains(b.Style)) return (null, L.T("admin.infoBanners.styleInvalid"));

        DateTimeOffset? start = null, end = null;
        if (!b.Permanent)
        {
            if (b.StartsAt is not { } s || b.EndsAt is not { } e) return (null, L.T("admin.infoBanners.periodMissing"));
            if (e <= s) return (null, L.T("admin.infoBanners.periodOrder"));
            (start, end) = (s.ToUniversalTime(), e.ToUniversalTime());
        }

        var id = Guid.TryParse(b.Id, out var g) ? g.ToString() : Guid.NewGuid().ToString();
        return (new InfoBanner(id, b.IsActive, title, text, linkUrl, linkLabel, b.Position, b.Style, b.Permanent, start, end, b.FullWidth), null);
    }

    /// <summary>
    /// Erlaubt sind http(s)-Adressen ohne Zugangsdaten und Pfade dieser Website ("/seite", nicht "//fremd.de" oder "/\fremd.de").
    /// Alles andere (javascript:, data:, mailto: …) wird abgelehnt.
    /// </summary>
    public static string? SafeLink(string url)
    {
        if (url.Any(char.IsWhiteSpace)) return null;
        if (url.StartsWith('/'))
            return url.Length > 1 && (url[1] == '/' || url[1] == '\\') ? null : url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrEmpty(uri.Host)) return null;
        return uri.AbsoluteUri;
    }

    /// <summary>Text ohne Steuer- und unsichtbare Formatzeichen; Zeilenumbrüche bleiben nur im Text. Leer ergibt null.</summary>
    static string? Clean(string? value, bool singleLine)
    {
        if (value == null) return null;
        var sb = new StringBuilder(value.Length);
        foreach (var c in value.Replace("\r\n", "\n"))
        {
            if (c == '\n') sb.Append(singleLine ? ' ' : '\n');
            else if (c == '\t') sb.Append(' ');
            // Cc (Steuerzeichen) und Cf (z. B. umgedrehte Schreibrichtung, unsichtbare Zeichen) fliegen raus
            else if (!char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format) sb.Append(c);
        }
        var text = sb.ToString().Trim();
        // Mehr als eine Leerzeile am Stück hilft niemandem
        while (text.Contains("\n\n\n", StringComparison.Ordinal)) text = text.Replace("\n\n\n", "\n\n", StringComparison.Ordinal);
        return text.Length == 0 ? null : text;
    }
}
