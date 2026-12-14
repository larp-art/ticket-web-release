namespace LarpArt.Domain.Entities;

public class InvitationToken
{
    public Guid Id { get; set; }
    public string Token { get; set; } = string.Empty;
    public string? RestrictToEmail { get; set; }
    public string CreatedByEmail { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public string? UsedByEmail { get; set; }
}
