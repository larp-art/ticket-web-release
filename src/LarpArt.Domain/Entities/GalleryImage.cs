namespace LarpArt.Domain.Entities;

public class GalleryImage
{
    public Guid Id { get; set; }
    public Guid GalleryId { get; set; }
    public Gallery Gallery { get; set; } = null!;
    public string ObjectKey { get; set; } = string.Empty;
    public string? ThumbKey { get; set; }
    public string? Caption { get; set; }
    public int SortOrder { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
