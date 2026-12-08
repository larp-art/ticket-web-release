using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>
/// what3words-Adresse einer Location (drei Wörter, z. B. <c>///gelb.haus.baum</c>): bezeichnet ein 3×3-m-Quadrat und hilft beim
/// Finden von Eingang, Parkplatz oder Lagerplatz. Gespeichert ohne „///“, in Kleinbuchstaben.
/// </summary>
public static partial class What3Words
{
    /// <summary>Drei Wörter aus Buchstaben (auch Umlaute und andere Schriften), durch Punkte getrennt.</summary>
    [GeneratedRegex(@"^\p{L}+(\p{M})*\.\p{L}+(\p{M})*\.\p{L}+(\p{M})*$")]
    private static partial Regex Words();

    /// <summary>Aus Eingabe („///a.b.c“, „a.b.c“, what3words.com/a.b.c oder w3w.co/a.b.c) die drei Wörter; leer = null. Fehlertext bei Unsinn.</summary>
    public static string? Normalize(string? input, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = input.Trim();
        var m = Regex.Match(s, @"^(?:https?://)?(?:www\.)?(?:what3words\.com|w3w\.co)/(?<w>[^/?#\s]+)", RegexOptions.IgnoreCase);
        if (m.Success) s = Uri.UnescapeDataString(m.Groups["w"].Value);
        s = s.TrimStart('/').Trim().ToLower(CultureInfo.InvariantCulture);
        if (s.Length > 100 || !Words().IsMatch(s))
        {
            error = L.T("locations.what3words.invalidWords");
            return null;
        }
        return s;
    }

    public static string Link(string words) => "https://what3words.com/" + Uri.EscapeDataString(words).Replace("%2E", ".", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Umrechnung über die what3words-API; nur mit <c>What3Words:ApiKey</c> in der Konfiguration, sonst Handeingabe.</summary>
public class What3WordsClient(IHttpClientFactory httpFactory, IConfiguration config)
{
    private string? Key => string.IsNullOrWhiteSpace(config["What3Words:ApiKey"]) ? null : config["What3Words:ApiKey"]!.Trim();
    private string Language => config["What3Words:Language"] is { Length: > 0 } l ? l : L.Language;
    public bool Enabled => Key != null;

    /// <summary>Drei Wörter zu Koordinaten (oder null mit Fehlertext).</summary>
    public async Task<(string? Words, string? Error)> FromCoordinatesAsync(double lat, double lng, CancellationToken ct)
    {
        var url = $"https://api.what3words.com/v3/convert-to-3wa?coordinates={lat.ToString(CultureInfo.InvariantCulture)},{lng.ToString(CultureInfo.InvariantCulture)}" +
                  $"&language={Uri.EscapeDataString(Language)}&key={Uri.EscapeDataString(Key!)}";
        var json = await GetAsync(url, ct);
        return json?["words"]?.GetValue<string>() is { } w ? (w, null) : (null, ErrorOf(json));
    }

    /// <summary>Koordinaten zu drei Wörtern (oder null mit Fehlertext).</summary>
    public async Task<((double Lat, double Lng)? Coordinates, string? Error)> ToCoordinatesAsync(string words, CancellationToken ct)
    {
        var url = $"https://api.what3words.com/v3/convert-to-coordinates?words={Uri.EscapeDataString(words)}&key={Uri.EscapeDataString(Key!)}";
        var json = await GetAsync(url, ct);
        if (json?["coordinates"] is JsonObject c && c["lat"] is JsonValue la && c["lng"] is JsonValue lo)
            return ((Math.Round(la.GetValue<double>(), 7), Math.Round(lo.GetValue<double>(), 7)), null);
        return (null, ErrorOf(json));
    }

    private async Task<JsonObject?> GetAsync(string url, CancellationToken ct)
    {
        try
        {
            using var response = await httpFactory.CreateClient().GetAsync(url, ct);
            return await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new JsonObject { ["error"] = new JsonObject { ["message"] = L.T("locations.what3words.unreachable") } };
        }
    }

    private static string ErrorOf(JsonObject? json) =>
        json?["error"]?["message"]?.GetValue<string>() is { } m ? "what3words: " + m : L.T("locations.what3words.noAnswer");
}
