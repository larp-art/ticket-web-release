namespace LarpArt.Domain.Entities;

public class LocationRoom
{
    public Guid Id { get; set; }
    public Guid LocationAreaId { get; set; }
    public LocationArea Area { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public int Capacity { get; set; } = 2;
    public string? Notes { get; set; }
    public int SortOrder { get; set; }
}
