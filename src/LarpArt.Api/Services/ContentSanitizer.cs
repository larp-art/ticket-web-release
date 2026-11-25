using System.Text.Json;
using System.Text.Json.Nodes;
using Ganss.Xss;

namespace LarpArt.Api.Services;

// Serverseitiges HTML-Sanitizing für alle Rich-Text-Felder, die von Admin/Editor gepflegt
// und öffentlich (dangerouslySetInnerHTML) gerendert werden. Editor ist eine niedrigere
// Vertrauensstufe als Admin — ohne Sanitizing könnte ein Editor-Account gespeicherten
// Skriptcode einschleusen, der bei jedem Seitenaufruf (auch dem eines Admins) ausgeführt wird.
public static class ContentSanitizer
{
    private static readonly HtmlSanitizer Sanitizer = Create();

    // Standard erlaubt nur http(s) — mailto-/tel-Links in Texten und Infomails würden ihr Ziel verlieren.
    private static HtmlSanitizer Create()
    {
        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedSchemes.Add("mailto");
        sanitizer.AllowedSchemes.Add("tel");
        return sanitizer;
    }

    // Block-Editor-Inhalt (Page.Content): JSON-Array von Blöcken, von denen nur "richtext"/
    // "centered-text"/"portrait" HTML-tragende Felder ("content"/"text") haben. Nicht-JSON
    // (Legacy-Format vor Einführung des Block-Editors) wird wie im Frontend (parseBlocks)
    // als einzelner roher HTML-String behandelt.
    public static string? SanitizeBlocks(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return content;

        JsonNode? node;
        try { node = JsonNode.Parse(content); }
        catch (JsonException) { return Sanitizer.Sanitize(content); }

        if (node is not JsonArray array) return Sanitizer.Sanitize(content);

        foreach (var item in array)
        {
            if (item is not JsonObject obj) continue;
            foreach (var field in new[] { "content", "text" })
            {
                if (obj[field] is JsonValue v && v.TryGetValue<string>(out var html))
                    obj[field] = Sanitizer.Sanitize(html);
            }
        }
        return node.ToJsonString();
    }

    // Einzelnes HTML-Feld ohne Block-Struktur (z.B. Gallery.Description, EventContent.Body).
    public static string? SanitizeHtml(string? html) =>
        string.IsNullOrWhiteSpace(html) ? html : Sanitizer.Sanitize(html);
}
