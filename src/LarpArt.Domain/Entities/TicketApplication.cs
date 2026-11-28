using LarpArt.Domain.Enums;

namespace LarpArt.Domain.Entities;

public class TicketApplication
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    public Guid PrimaryTicketTypeId { get; set; }
    public TicketType PrimaryTicketType { get; set; } = null!;

    public Guid? SecondaryTicketTypeId { get; set; }
    public TicketType? SecondaryTicketType { get; set; }

    public Guid? FallbackStandardTicketTypeId { get; set; }
    public TicketType? FallbackStandardTicketType { get; set; }

    public ApplicationStatus Status { get; set; } = ApplicationStatus.Pending;
    public string? ApplicationText { get; set; }
    public string? AdminNotes { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; set; }

    public Guid? ResultingTicketId { get; set; }
    public Ticket? ResultingTicket { get; set; }
}
