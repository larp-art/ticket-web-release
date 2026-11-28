using LarpArt.Domain.Enums;

namespace LarpArt.Domain.Entities;

public class EventContent
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    public string Title { get; set; } = string.Empty;
    public string? TitleEn { get; set; }
    public ContentType ContentType { get; set; } = ContentType.Html;
    public string Body { get; set; } = string.Empty;
    public string? BodyEn { get; set; }
    public int SortOrder { get; set; } = 0;
    public bool IsPublished { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
