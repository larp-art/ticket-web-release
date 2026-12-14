namespace LarpArt.Domain.Entities;

public class DistributionAssignment
{
    public Guid Id { get; set; }
    public Guid RoomId { get; set; }
    public DistributionRoom Room { get; set; } = null!;
    public Guid RegistrationId { get; set; }
    public Registration Registration { get; set; } = null!;
    public int SlotIndex { get; set; }
}
