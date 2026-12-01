namespace LarpArt.Domain.Entities;

public class DistributionPosition
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public string? BackgroundImageUrl { get; set; }
    public Guid? SourceAreaId { get; set; }
    public ICollection<DistributionRoom> Rooms { get; set; } = [];
}
