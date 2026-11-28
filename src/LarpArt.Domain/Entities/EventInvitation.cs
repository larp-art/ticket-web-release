namespace LarpArt.Domain.Entities;

public class EventInvitation
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public string Email { get; set; } = string.Empty;
    public DateTime InvitedAt { get; set; } = DateTime.UtcNow;
    public bool InvitationSent { get; set; }
    public DateTime? SentAt { get; set; }
}
