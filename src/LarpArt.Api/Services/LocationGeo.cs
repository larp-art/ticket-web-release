using System.Globalization;
using System.Text.RegularExpressions;
using LarpArt.Domain.Entities;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>
/// Koordinaten einer Location: gespeichert als Breiten-/Längengrad (WGS 84). Fehlen sie, werden sie aus dem Google-Maps-Link gelesen
/// (Einbettung <c>!2d…!3d…</c>, Ortsmarke <c>!3d…!4d…</c>, <c>@lat,lng</c> oder <c>q=lat,lng</c>). Links zur Karte baut die Instanz
/// aus den Koordinaten selbst.
/// </summary>
public static partial class LocationGeo
{
    private const string Num = @"(-?\d{1,3}(?:\.\d+)?)";

    public static bool Valid(double? lat, double? lng) =>
        lat is { } a && lng is { } b && double.IsFinite(a) && double.IsFinite(b) && Math.Abs(a) <= 90 && Math.Abs(b) <= 180 && !(a == 0 && b == 0);

    /// <summary>Koordinaten aus einem Google-Maps-Link (Einbettung oder normaler Link), sonst null.</summary>
    public static (double Lat, double Lng)? FromMapsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = Uri.UnescapeDataString(url.Trim());
        foreach (var (regex, latFirst) in Patterns)
        {
            var m = regex.Match(u);
            if (!m.Success) continue;
            var first = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var second = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var (lat, lng) = latFirst ? (first, second) : (second, first);
            if (Valid(lat, lng)) return (Math.Round(lat, 7), Math.Round(lng, 7));
        }
        return null;
    }

    private static readonly (Regex Regex, bool LatFirst)[] Patterns =
    [
        (PinRegex(), true),       // Ortsmarke im Link: !3d<lat>!4d<lng>
        (AtRegex(), true),        // /@<lat>,<lng>,15z
        (QueryRegex(), true),     // ?q=<lat>,<lng>, query=, ll=, center=
        (EmbedRegex(), false),    // Einbettung: !2d<lng>!3d<lat>
    ];

    [GeneratedRegex(@"!3d" + Num + @"!4d" + Num)] private static partial Regex PinRegex();
    [GeneratedRegex(@"/@" + Num + @"," + Num)] private static partial Regex AtRegex();
    [GeneratedRegex(@"[?&](?:q|query|ll|center|destination)=" + Num + @"\s*,\s*" + Num)] private static partial Regex QueryRegex();
    [GeneratedRegex(@"!2d" + Num + @"!3d" + Num)] private static partial Regex EmbedRegex();

    /// <summary>Gespeicherte Koordinaten, sonst die aus dem Google-Maps-Link.</summary>
    public static (double Lat, double Lng)? Of(Location l) =>
        Valid(l.Latitude, l.Longitude) ? (l.Latitude!.Value, l.Longitude!.Value) : FromMapsUrl(l.GoogleMapsUrl);

    private static string F(double d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Link zu Google Maps aus den Koordinaten.</summary>
    public static string GoogleLink(double lat, double lng) => $"https://www.google.com/maps/search/?api=1&query={F(lat)},{F(lng)}";
}

/// <summary>Lizenz und Urheber an Dokumenten und Grundrissen: Weitergabe an Hubs nur mit Lizenz und Urheber oder KI-Kennzeichen.</summary>
public static class LocationFileRights
{
    /// <summary>SPDX-Kennungen; LicenseRef-Permission = der Rechteinhaber erlaubt die Weitergabe an Verzeichnisse.</summary>
    public static readonly string[] Licenses =
        ["CC0-1.0", "CC-BY-4.0", "CC-BY-SA-4.0", "CC-BY-NC-4.0", "CC-BY-NC-SA-4.0", "CC-BY-ND-4.0", "LicenseRef-Permission"];

    public static bool Shareable(string? license, string? author, bool aiGenerated) =>
        !string.IsNullOrWhiteSpace(license) && (!string.IsNullOrWhiteSpace(author) || aiGenerated);

    /// <summary>Prüft und bereinigt die Angaben; Fehlertext oder null.</summary>
    public static string? Normalize(FileRightsRequest req, out string? license, out string? author)
    {
        license = string.IsNullOrWhiteSpace(req.License) ? null : req.License.Trim();
        author = string.IsNullOrWhiteSpace(req.Author) ? null : req.Author.Trim();
        if (license != null && !Licenses.Contains(license)) return L.T("locations.rights.unknownLicense");
        if (author is { Length: > 200 }) return L.T("locations.rights.authorTooLong");
        return null;
    }
}

public record FileRightsRequest(string? License, string? Author, bool AiGenerated);
