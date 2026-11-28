using LarpArt.Domain.Enums;

namespace LarpArt.Domain.Entities;

public class Ticket
{
    public Guid Id { get; set; }
    public Guid TicketTypeId { get; set; }
    public TicketType TicketType { get; set; } = null!;

    public Guid OrderId { get; set; }
    public Order Order { get; set; } = null!;

    public TicketCategory Category { get; set; } = TicketCategory.Standard;
    public string? TicketCode { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
