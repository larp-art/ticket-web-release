using LarpArt.Domain.Enums;

namespace LarpArt.Domain.Entities;

public class TicketType
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public int TotalCapacity { get; set; }
    public int MaxPerUser { get; set; } = 3;
    public bool RequiresApplication { get; set; } = false;
    public bool HasPrimarySecondaryChoice { get; set; } = false;
    public bool IsActive { get; set; } = true;

    public ICollection<Ticket> Tickets { get; set; } = [];
    public ICollection<TicketApplication> Applications { get; set; } = [];
}
