using LarpArt.Domain.Enums;

namespace LarpArt.Domain.Entities;

public class Order
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public string CreatedFromIp { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ConfirmedAt { get; set; }

    public ICollection<Ticket> Tickets { get; set; } = [];

    public void Confirm()
    {
        Status = OrderStatus.Confirmed;
        ConfirmedAt = DateTime.UtcNow;
    }

    public void Cancel()
    {
        Status = OrderStatus.Cancelled;
    }
}
