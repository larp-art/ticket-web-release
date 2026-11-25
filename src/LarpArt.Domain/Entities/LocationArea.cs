namespace LarpArt.Domain.Entities;

public class LocationArea
{
    public Guid Id { get; set; }
    public Guid LocationId { get; set; }
    public Location Location { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public string? BackgroundImageUrl { get; set; }
    /// <summary>Lizenz und Urheber des Grundrisses; ohne Lizenz geht er nicht an Location-Hubs. Neuer Grundriss = Angaben neu setzen.</summary>
    public string? FloorPlanLicense { get; set; }
    public string? FloorPlanAuthor { get; set; }
    public bool FloorPlanAiGenerated { get; set; }
    public ICollection<LocationRoom> Rooms { get; set; } = [];
}
