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

    /// <summary>Passwort der Galerie als Hash; null = offen für alle.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Wechselt mit jedem neuen oder entfernten Passwort: Freigaben zum alten Passwort gelten dann nicht mehr.</summary>
    public Guid PasswordStamp { get; set; }

    /// <summary>
    /// Bilder liegen in einem nicht öffentlichen Bucket und gehen nur über befristete, signierte Links hinaus. Ohne den Haken
    /// sperrt ein Passwort nur die Seite; die Bilder bleiben unter ihrer öffentlichen Adresse erreichbar.
    /// </summary>
    public bool PrivateImages { get; set; }

    public ICollection<GalleryImage> Images { get; set; } = [];
}
