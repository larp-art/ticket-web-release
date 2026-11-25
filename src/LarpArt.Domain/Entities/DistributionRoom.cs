namespace LarpArt.Domain.Entities;

public class DistributionRoom
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;
    public Guid? PositionId { get; set; }
    public DistributionPosition? Position { get; set; }
    public string Name { get; set; } = string.Empty;
    public int BedCount { get; set; } = 2;
    public string? PositionDetail { get; set; }
    public int SortOrder { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public Guid? SourceRoomId { get; set; }
    public ICollection<DistributionAssignment> Assignments { get; set; } = [];
}
