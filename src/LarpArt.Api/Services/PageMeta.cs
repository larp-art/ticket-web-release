using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpArt.Api.Services;

/// <summary>Was eine Linkvorschau (WhatsApp, Signal, Telegram, Discord, Facebook, Suchmaschinen) über eine Seite erfährt.</summary>
/// <param name="Title">Titel der Seite; null = Startseite oder unbekannte Seite (dann nur der Name der Webseite).</param>
public sealed record PageMeta(string SiteName, string? Title, string? Description, string? ImageUrl, string Url);

/// <summary>
/// Kopf der index.html für Linkvorschauen. Die Oberfläche ist eine Single-Page-App: Messenger führen kein JavaScript aus und
/// sähen sonst für jede Seite nur den festen Titel der index.html. Der nginx des Frontend-Containers holt diesen Kopf per SSI
/// (frontend/nginx.conf, MetaController) und setzt ihn statt des festen Titels ein.
/// </summary>
public static partial class PageMetaHtml
{
    public const int DescriptionLength = 200;

    public static string Render(PageMeta meta)
    {
        var title = string.IsNullOrWhiteSpace(meta.Title) || string.Equals(meta.Title.Trim(), meta.SiteName, StringComparison.OrdinalIgnoreCase)
            ? null : meta.Title.Trim();
        var sb = new StringBuilder();
        sb.Append("<title>").Append(Encode(title == null ? meta.SiteName : $"{title} – {meta.SiteName}")).Append("</title>\n");
        if (meta.Description != null) Meta(sb, "name", "description", meta.Description);
        Meta(sb, "property", "og:type", "website");
        Meta(sb, "property", "og:site_name", meta.SiteName);
        Meta(sb, "property", "og:title", title ?? meta.SiteName);
        if (meta.Description != null) Meta(sb, "property", "og:description", meta.Description);
        Meta(sb, "property", "og:url", meta.Url);
        if (meta.ImageUrl != null) Meta(sb, "property", "og:image", meta.ImageUrl);
        Meta(sb, "name", "twitter:card", meta.ImageUrl != null ? "summary_large_image" : "summary");
        return sb.ToString();
    }

    static void Meta(StringBuilder sb, string attr, string key, string content) =>
        sb.Append("<meta ").Append(attr).Append("=\"").Append(key).Append("\" content=\"").Append(Encode(content)).Append("\" />\n");

    // HtmlEncode maskiert < > & " ' — reicht für Text zwischen Tags und in Attributen mit doppelten Anführungszeichen
    static string Encode(string s) => WebUtility.HtmlEncode(s);

    /// <summary>Reiner Text aus HTML (Tags, Entities, Leerraum), gekürzt auf etwa <paramref name="max"/> Zeichen am Wortende.</summary>
    public static string? TextFromHtml(string? html, int max = DescriptionLength)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var text = Tags().Replace(BlockEnds().Replace(html, " "), "");
        text = WebUtility.HtmlDecode(text);
        text = Spaces().Replace(text, " ").Trim();
        if (text.Length == 0) return null;
        if (text.Length <= max) return text;
        var cut = text.LastIndexOf(' ', max);
        return (cut > max / 2 ? text[..cut] : text[..max]).TrimEnd(' ', ',', ';', ':', '-', '–') + " …";
    }

    /// <summary>Text des ersten Text-Bausteins einer Seite (Block-Editor: JSON-Array; älteres Format: rohes HTML).</summary>
    public static string? TextFromBlocks(string? content)
    {
        if (Blocks(content) is not { } blocks) return TextFromHtml(content);
        foreach (var block in blocks)
        {
            if (block.ValueKind != JsonValueKind.Object) continue;
            foreach (var field in new[] { "content", "text" })
            {
                if (Str(block, field) is { } html && TextFromHtml(html) is { } text) return text;
            }
        }
        return null;
    }

    /// <summary>Erstes Bild aus den Bausteinen einer Seite (Bild- oder Portrait-Baustein).</summary>
    public static string? FirstImageFromBlocks(string? content)
    {
        foreach (var block in Blocks(content) ?? [])
        {
            if (block.ValueKind != JsonValueKind.Object) continue;
            var url = Str(block, "type") switch
            {
                "image" => Str(block, "url") ?? (block.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array
                    && imgs.GetArrayLength() > 0 && imgs[0].ValueKind == JsonValueKind.Object ? Str(imgs[0], "url") : null),
                "portrait" => Str(block, "imageUrl"),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(url)) return url;
        }
        return null;
    }

    /// <summary>Bausteine des Block-Editors; null = kein JSON-Array (leer oder älteres Format mit rohem HTML, wie parseBlocks im
    /// Frontend).</summary>
    static List<JsonElement>? Blocks(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return [];
        try
        {
            using var doc = JsonDocument.Parse(content);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().Select(b => b.Clone()).ToList() : null;
        }
        catch (JsonException) { return null; }
    }

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Absolute Adresse für og:image/og:url: Mediathek-Pfade (/uploads/…) relativ zur Webseite, http(s) unverändert,
    /// alles andere (data:, javascript:, kaputte Angaben) gar nicht.</summary>
    public static string? Absolute(string? url, string siteUrl)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (url.StartsWith('/') && !url.StartsWith("//")) return siteUrl.TrimEnd('/') + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u.AbsoluteUri : null;
    }

    [GeneratedRegex(@"<\s*(br|/p|/div|/li|/h[1-6])\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnds();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
