using System.Text.Json;
using System.Text.RegularExpressions;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>Platz einer Kachel im Raster: Spalte X und Zeile Y, beide ab 0.</summary>
public sealed record DashboardTilePosition(int X, int Y);

/// <summary>Aussehen einer Kachel. Background: Farbe als #rrggbb, null = Standard (Fläche des Farbschemas).</summary>
public sealed record DashboardTileStyle(string? Background);

/// <summary>
/// Anordnung der Kacheln auf dem Dashboard (/admin), vom Admin festgelegt, gilt für alle, die das Dashboard sehen.
/// Zwei Raster wie auf einem Handy-Startbildschirm: Wide mit <see cref="DashboardLayouts.WideColumns"/> Spalten (ab Tablet-Breite) und
/// Narrow mit <see cref="DashboardLayouts.NarrowColumns"/> (Handy). Schlüssel sind die Kacheln: die festen ("events", "tickets", …) und
/// die der Addons ("addon:&lt;Addon-Key&gt;:&lt;Eintrag-Id&gt;"). Kacheln ohne Platz setzt die Seite auf die erste freie Stelle.
/// Tiles: Hintergrund je Kachel; Background: Hintergrund aller Kacheln ohne eigene Farbe.
/// </summary>
public sealed record DashboardLayout(
    Dictionary<string, DashboardTilePosition>? Wide,
    Dictionary<string, DashboardTilePosition>? Narrow,
    Dictionary<string, DashboardTileStyle>? Tiles,
    string? Background);

/// <summary>Regeln der Dashboard-Anordnung (SiteSettings.DashboardLayoutJson): Prüfen beim Speichern, Lesen.</summary>
public static partial class DashboardLayouts
{
    public const int WideColumns = 8, NarrowColumns = 4, MaxRows = 40, MaxTiles = 100;

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9:_-]{0,99}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorPattern();

    public static readonly DashboardLayout Empty = new(null, null, null, null);

    /// <summary>Gespeicherte Anordnung; Unlesbares ergibt die Vorgabe statt eines Fehlers auf dem Dashboard.</summary>
    public static DashboardLayout Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Empty;
        try { return JsonSerializer.Deserialize<DashboardLayout>(json, Json) ?? Empty; }
        catch (JsonException) { return Empty; }
    }

    /// <summary>Nichts eingestellt (alles Vorgabe) wird als null gespeichert.</summary>
    public static string? Write(DashboardLayout layout) =>
        layout.Wide == null && layout.Narrow == null && layout.Tiles == null && layout.Background == null
            ? null
            : JsonSerializer.Serialize(layout, Json);

    /// <summary>
    /// Prüft die Anordnung aus dem Dashboard. Liefert die bereinigte Fassung (leere Teile als null, Farben klein geschrieben) oder eine
    /// Fehlermeldung in der Sprache des Aufrufs. Zwei Kacheln auf demselben Platz sind ein Fehler, keine stille Korrektur.
    /// </summary>
    public static (DashboardLayout? Layout, string? Error) Validate(DashboardLayout? input)
    {
        if (input == null) return (Empty, null);

        var (wide, wideError) = Positions(input.Wide, WideColumns);
        if (wideError != null) return (null, wideError);
        var (narrow, narrowError) = Positions(input.Narrow, NarrowColumns);
        if (narrowError != null) return (null, narrowError);

        Dictionary<string, DashboardTileStyle>? tiles = null;
        if (input.Tiles is { Count: > 0 })
        {
            if (input.Tiles.Count > MaxTiles) return (null, L.T("admin.dashboardLayout.tooMany", ("max", MaxTiles)));
            tiles = [];
            foreach (var (key, style) in input.Tiles)
            {
                if (!KeyPattern().IsMatch(key)) return (null, L.T("admin.dashboardLayout.invalidKey", ("key", key)));
                var (color, colorError) = Color(style?.Background);
                if (colorError != null) return (null, colorError);
                if (color != null) tiles[key] = new DashboardTileStyle(color);
            }
            if (tiles.Count == 0) tiles = null;
        }

        var (background, backgroundError) = Color(input.Background);
        if (backgroundError != null) return (null, backgroundError);

        return (new DashboardLayout(wide, narrow, tiles, background), null);
    }

    static (Dictionary<string, DashboardTilePosition>? Positions, string? Error) Positions(
        Dictionary<string, DashboardTilePosition>? input, int columns)
    {
        if (input is not { Count: > 0 }) return (null, null);
        if (input.Count > MaxTiles) return (null, L.T("admin.dashboardLayout.tooMany", ("max", MaxTiles)));
        var result = new Dictionary<string, DashboardTilePosition>();
        var taken = new HashSet<(int, int)>();
        foreach (var (key, pos) in input)
        {
            if (!KeyPattern().IsMatch(key)) return (null, L.T("admin.dashboardLayout.invalidKey", ("key", key)));
            if (pos == null || pos.X < 0 || pos.X >= columns || pos.Y < 0 || pos.Y >= MaxRows)
                return (null, L.T("admin.dashboardLayout.invalidPosition", ("key", key), ("columns", columns), ("rows", MaxRows)));
            if (!taken.Add((pos.X, pos.Y))) return (null, L.T("admin.dashboardLayout.samePlace", ("key", key)));
            result[key] = pos;
        }
        return (result, null);
    }

    static (string? Color, string? Error) Color(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return (null, null);
        return ColorPattern().IsMatch(v) ? (v.ToLowerInvariant(), null) : (null, L.T("admin.dashboardLayout.invalidColor", ("value", v)));
    }
}
