using System.Text.Json;
using System.Text.RegularExpressions;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>
/// Gezeichneter Plan (Gegenstück: frontend/src/utils/sitePlan/types.ts). Koordinaten in Planeinheiten: bei einem Hintergrundbild
/// dessen Pixel, sonst frei gewählt. <see cref="UnitsPerMeter"/> ist der Maßstab, null = noch nicht festgelegt. Flächen, Längen und
/// Abstände werden immer daraus berechnet und nie gespeichert.
/// </summary>
public sealed partial class SitePlanDocument
{
    public const string FormatName = "larp-art.site-plan";
    public const int MaxShapes = 1000, MaxPoints = 500, MaxNameLength = 120;

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = 1;
    public double Width { get; set; }
    public double Height { get; set; }
    public double? UnitsPerMeter { get; set; }
    /// <summary>Deckkraft des Hintergrundbilds (0–1)</summary>
    public double ImageOpacity { get; set; } = 1;
    /// <summary>Senkrechte Streckung von Bild und Formen gegenüber dem ursprünglichen Seitenverhältnis. Höhe und Formen sind schon
    /// gestreckt, der Wert gilt für das Bild und zum Zurückstellen. 1 = unverzerrt (auch bei älteren Plänen).</summary>
    public double ImageStretch { get; set; } = 1;
    /// <summary>Breite neuer Wege in Metern</summary>
    public double WayWidth { get; set; } = 2;
    /// <summary>Abstände werden zum nächsten Platz immer gezeigt, zu weiteren Nachbarn bis zu dieser Entfernung (Meter)</summary>
    public double NeighborLimit { get; set; } = 20;
    /// <summary>Rasterweite in Metern</summary>
    public double GridStep { get; set; } = 1;
    public SitePlanShow Show { get; set; } = new();
    public List<SitePlanShape> Shapes { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static SitePlanDocument Parse(string json) => JsonSerializer.Deserialize<SitePlanDocument>(json, Options) ?? new();

    /// <summary>Platz, der Teilnehmende aufnimmt</summary>
    public SitePlanShape? FindPlot(Guid id) => Shapes.FirstOrDefault(s => s.Id == id && s.TakesPeople);

    /// <summary>Fehlertext oder null. Werte außerhalb der Grenzen werden abgelehnt, nicht stillschweigend geändert.</summary>
    public string? Validate()
    {
        static bool In(double v, double min, double max) => double.IsFinite(v) && v >= min && v <= max;

        if (Format != FormatName || Version != 1) return L.T("siteplan.document.unknownFormat");
        if (!In(Width, 50, 50_000) || !In(Height, 50, 50_000)) return L.T("siteplan.document.invalidSize");
        if (UnitsPerMeter is { } upm && !In(upm, 0.001, 100_000)) return L.T("siteplan.document.invalidScale");
        if (!In(ImageOpacity, 0, 1) || !In(ImageStretch, 0.0005, 2000) || !In(WayWidth, 0.1, 100) || !In(NeighborLimit, 0, 10_000) || !In(GridStep, 0.1, 1000))
            return L.T("siteplan.document.invalidSettings");
        if (Show == null || Shapes == null) return L.T("siteplan.document.incomplete");
        if (Shapes.Count > MaxShapes) return L.T("siteplan.document.tooManyShapes", ("max", MaxShapes));
        if (Shapes.Any(s => s == null) || Shapes.Select(s => s.Id).Distinct().Count() != Shapes.Count) return L.T("siteplan.document.invalidShapes");

        foreach (var s in Shapes)
        {
            var way = s.Kind == SitePlanShape.Way;
            if (!way && !SitePlanShape.AreaKinds.Contains(s.Kind)) return L.T("siteplan.shape.unknownKind");
            if (s.Name == null || s.Name.Length > MaxNameLength) return L.T("siteplan.shape.nameTooLong", ("max", MaxNameLength));
            if (s.Points == null || s.Points.Count < (way ? 2 : 3) || s.Points.Count > MaxPoints) return L.T("siteplan.shape.pointCount");
            // Etwas über den Rand hinaus ist erlaubt (z. B. ein Weg, der aus dem Plan führt)
            if (s.Points.Any(p => p is not { Length: 2 } || !In(p[0], -Width, 2 * Width) || !In(p[1], -Height, 2 * Height)))
                return L.T("siteplan.shape.invalidPoints");
            if (!double.IsFinite(s.Angle) || Math.Abs(s.Angle) > 360) return L.T("siteplan.shape.invalidRotation");
            if (way != s.Width.HasValue || (s.Width is { } w && !In(w, 0.1, 100))) return L.T("siteplan.shape.invalidWayWidth");
            if (s.Capacity is < 1 or > 10_000) return L.T("siteplan.shape.invalidCapacity");
            if (s.Color != null && !ColorPattern().IsMatch(s.Color)) return L.T("groups.camp.colorInvalid");
        }
        return null;
    }

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z")]
    private static partial Regex ColorPattern();
}

/// <summary>Was im Plan eingeblendet ist</summary>
public sealed class SitePlanShow
{
    public bool Areas { get; set; } = true;
    public bool Distances { get; set; } = true;
    public bool Totals { get; set; } = true;
    public bool Grid { get; set; }
}

public sealed class SitePlanShape
{
    public const string Way = "way";
    /// <summary>Zeltplatz, Hütte/Gebäude, Zimmer, sonstige Fläche</summary>
    public static readonly string[] AreaKinds = ["pitch", "hut", "room", "other"];

    public Guid Id { get; set; }
    public string Kind { get; set; } = "other";
    public string Name { get; set; } = "";
    /// <summary>Eckpunkte: bei Flächen geschlossen, bei Wegen die Mittellinie</summary>
    public List<double[]> Points { get; set; } = [];
    /// <summary>Weiche Kurve durch die Punkte statt gerader Kanten</summary>
    public bool Curved { get; set; }
    /// <summary>Drehung in Grad, Bezug für Länge und Breite im Editor (die Punkte sind schon gedreht)</summary>
    public double Angle { get; set; }
    /// <summary>Nur Wege: Breite in Metern</summary>
    public double? Width { get; set; }
    public string? Color { get; set; }
    public Guid? CampGroupId { get; set; }
    /// <summary>Nimmt Teilnehmende auf (Ziel in der Spielerverteilung)</summary>
    public bool Assignable { get; set; }
    /// <summary>Platzzahl, null = unbegrenzt</summary>
    public int? Capacity { get; set; }
    /// <summary>Abstände zu Nachbarn berechnen</summary>
    public bool Distances { get; set; }
    /// <summary>Form beibehalten: Im Editor nur Griffe am Rahmen, die Kanten verschieben sich parallel (nur Bedienung)</summary>
    public bool KeepShape { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool TakesPeople => Assignable && Kind != Way;
}
