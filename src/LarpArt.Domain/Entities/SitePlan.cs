namespace LarpArt.Domain.Entities;

/// <summary>
/// Maßstabgetreu gezeichneter Plan eines Areals der Spielerverteilung (Zeltplätze, Hütten, Zimmer, Wege). Das Hintergrundbild ist
/// das des Areals (<see cref="DistributionPosition.BackgroundImageUrl"/>), ohne Bild wird auf leerem Grund gezeichnet.
/// </summary>
public class SitePlan
{
    public Guid PositionId { get; set; }
    public DistributionPosition Position { get; set; } = null!;
    /// <summary>Zeichnung als JSON (LarpArt.Api.Services.SitePlanDocument)</summary>
    public string Json { get; set; } = "{}";
    /// <summary>Zählt mit jedem Speichern hoch: Wer mit einem älteren Stand speichert, überschreibt nichts unbemerkt.</summary>
    public int Revision { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Plan als Vorlage an einer Location. Eigene Kopie samt Bild, unabhängig vom Grundriss der Location-Areale: Der kann an
/// Location-Hubs gehen, ein Planbild (z. B. ein Kartenausschnitt) darf das nicht.
/// </summary>
public class SitePlanTemplate
{
    public const int MaxNameLength = 120;

    public Guid Id { get; set; }
    public Guid LocationId { get; set; }
    public Location Location { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string Json { get; set; } = "{}";
    public string? BackgroundImageUrl { get; set; }
    public DateTime UpdatedAt { get; set; }
}
