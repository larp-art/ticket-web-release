using System.Text.Json;

namespace LarpArt.Api.Services;

/// <summary>
/// Kartendienste der Instanz (SiteSettings.MapSettingsJson, Einstellungen → Location): welche Dienste die Seite benutzt und welche
/// Karte auf der Veranstaltungsseite eingebettet wird. Alles aus = keine Karte, keine Kartenlinks, kein what3words.
/// Nie gespeichert = Verhalten vor dieser Einstellung: Google Maps eingebettet, what3words-Link am Ort.
/// </summary>
public sealed class MapSettings
{
    public const string EmbedNone = "none", EmbedGoogle = "google", EmbedOpenStreetMap = "osm";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool Google { get; set; } = true;
    public bool OpenStreetMap { get; set; }
    /// <summary>HERE WeGo (Niederlande): nur als Link, die Seite lässt sich nicht einbetten.</summary>
    public bool Here { get; set; }
    public bool What3Words { get; set; } = true;

    /// <summary>Eingebettete Karte der Veranstaltungsseite: none, google oder osm. Nur ein eingeschalteter Dienst zählt.</summary>
    public string Embed { get; set; } = EmbedGoogle;
    /// <summary>Die eingebettete Karte lädt erst nach einem Klick des Besuchers; vorher geht nichts an den Kartendienst.</summary>
    public bool EmbedOnClick { get; set; }

    public static MapSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return (JsonSerializer.Deserialize<MapSettings>(json, Json) ?? new()).Normalize(); }
        catch (JsonException) { return new(); }
    }

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    /// <summary>Unbekannte oder abgeschaltete Einbettung = keine Einbettung.</summary>
    public MapSettings Normalize()
    {
        Embed = Embed?.Trim().ToLowerInvariant() switch
        {
            EmbedGoogle when Google => EmbedGoogle,
            EmbedOpenStreetMap when OpenStreetMap => EmbedOpenStreetMap,
            _ => EmbedNone,
        };
        return this;
    }
}
