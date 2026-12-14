namespace LarpArt.Domain.Entities;

public class Gallery
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string R2Bucket { get; set; } = string.Empty;
    public string R2Prefix { get; set; } = string.Empty;
    public string? CoverImageKey { get; set; }
    public int SortOrder { get; set; }
    public bool IsPublished { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<GalleryImage> Images { get; set; } = [];
}
