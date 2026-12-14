namespace LarpArt.Domain.Entities;

public class InfomailItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CategoryId { get; set; }
    public InfomailCategory Category { get; set; } = null!;
    public string Label { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Type { get; set; } = "checkbox";
    public string? RadioGroup { get; set; }
    public int SortOrder { get; set; }
    public string? DefaultContent { get; set; }
}
