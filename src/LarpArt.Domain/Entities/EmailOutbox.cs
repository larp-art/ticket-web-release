namespace LarpArt.Domain.Entities;

public class EmailOutbox
{
    public Guid Id { get; set; }
    public string To { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string HtmlBody { get; set; } = string.Empty;
    // Human-readable label for the admin panel, e.g. "Status: Bestätigt — Max Mustermann"
    public string Label { get; set; } = string.Empty;
    public Guid? RegistrationId { get; set; }
    // Confirmation | StatusChange | ApplicationRequired
    public string? EmailType { get; set; }
    // Pending | Sent | Failed | Superseded
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
    public string? Error { get; set; }
}
