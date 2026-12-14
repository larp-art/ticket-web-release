namespace LarpArt.Domain.Entities;

public class InfomailTemplatePart
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TemplateId { get; set; }
    public InfomailTemplate Template { get; set; } = null!;
    public Guid CategoryId { get; set; }
    public int SortOrder { get; set; }
    public string SelectedItemIds { get; set; } = string.Empty;
    public string? TicketTypeFilter { get; set; }
}
