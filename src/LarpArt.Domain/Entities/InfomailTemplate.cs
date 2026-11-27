namespace LarpArt.Domain.Entities;

public class InfomailTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string? AssignedTicketTypes { get; set; }
    public ICollection<InfomailTemplatePart> Parts { get; set; } = [];
}
