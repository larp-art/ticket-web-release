using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace LarpArt.Api.Services;

public record RssItem(string Guid, string Title, string Link, string Description, DateTime PubDateUtc);

// Erzeugt den RSS-2.0-Feed der kommenden Veranstaltungen (GET /api/events/feed.rss) — Gegenstück zum Kalender-Abo
// (IcsCalendarWriter), für Feedreader und LARP-Kalender/Portale, die neue Termine automatisch übernehmen.
// Escaping übernimmt der XmlWriter; die Beschreibung ist reiner Text, zusätzlich HTML-kodiert, weil Feedreader
// <description> als HTML anzeigen.
public static partial class RssFeedWriter
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static byte[] Write(string title, string siteLink, string selfLink, string description, IEnumerable<RssItem> items, DateTime nowUtc)
    {
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true };
        using (var xml = XmlWriter.Create(ms, settings))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("rss");
            xml.WriteAttributeString("version", "2.0");
            xml.WriteAttributeString("xmlns", "atom", null, "http://www.w3.org/2005/Atom");
            xml.WriteStartElement("channel");
            xml.WriteElementString("title", title);
            xml.WriteElementString("link", siteLink);
            xml.WriteElementString("description", description);
            xml.WriteElementString("language", "de");
            xml.WriteElementString("lastBuildDate", RfcDate(nowUtc));
            xml.WriteElementString("ttl", "60");
            xml.WriteStartElement("atom", "link", "http://www.w3.org/2005/Atom");
            xml.WriteAttributeString("href", selfLink);
            xml.WriteAttributeString("rel", "self");
            xml.WriteAttributeString("type", "application/rss+xml");
            xml.WriteEndElement();

            foreach (var item in items)
            {
                xml.WriteStartElement("item");
                xml.WriteElementString("title", item.Title);
                xml.WriteElementString("link", item.Link);
                xml.WriteElementString("description", EncodeText(item.Description));
                xml.WriteElementString("pubDate", RfcDate(item.PubDateUtc));
                xml.WriteStartElement("guid");
                xml.WriteAttributeString("isPermaLink", "false");
                xml.WriteString(item.Guid);
                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }
        return ms.ToArray();
    }

    // Nur die HTML-Sonderzeichen kodieren (WebUtility.HtmlEncode machte aus Umlauten Zahlen-Entities)
    private static string EncodeText(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // RFC 822 (mit vierstelligem Jahr), wie RSS 2.0 es verlangt
    private static string RfcDate(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture);

    /// <summary>Zeitraum wie auf der Eventseite: "Sa., 12.04.2027 – So., 13.04.2027", mit Uhrzeit bei HasTime.
    /// Start/Ende sind Ortszeit (siehe IcsCalendarWriter), deshalb ohne Umrechnung.</summary>
    public static string DateRange(DateTime start, DateTime end, bool hasTime)
    {
        var fmt = hasTime ? "ddd, dd.MM.yyyy HH:mm" : "ddd, dd.MM.yyyy";
        var from = start.ToString(fmt, De);
        if (end <= start) return from;
        if (end.Date == start.Date) return hasTime ? $"{from} – {end.ToString("HH:mm", De)}" : from;
        return $"{from} – {end.ToString(fmt, De)}";
    }

    /// <summary>Text aus (Rich-Text-)HTML: Tags weg, Entities dekodiert, Leerraum zusammengefasst, auf maxLength gekürzt.</summary>
    public static string PlainText(string? html, int maxLength = 300)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var text = TagRegex().Replace(html, " ");
        text = WebUtility.HtmlDecode(text);
        text = WhitespaceRegex().Replace(text, " ").Trim();
        if (text.Length <= maxLength) return text;
        var cut = text[..maxLength];
        var space = cut.LastIndexOf(' ');
        return (space > maxLength / 2 ? cut[..space] : cut).TrimEnd(',', '.', ';', ':', '-') + " …";
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
