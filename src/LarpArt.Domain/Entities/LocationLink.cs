namespace LarpArt.Domain.Entities;

public class LocationLink
{
    public Guid Id { get; set; }
    public Guid LocationId { get; set; }
    public Location Location { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public int SortOrder { get; set; } = 0;
}
