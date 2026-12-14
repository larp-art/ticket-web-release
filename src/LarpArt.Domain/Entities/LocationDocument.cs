namespace LarpArt.Domain.Entities;

public class LocationDocument
{
    public Guid Id { get; set; }
    public Guid LocationId { get; set; }
    public Location Location { get; set; } = null!;

    public string FileName { get; set; } = string.Empty;
    // Serverpfad: nie in API-Antworten ausgeben (Download läuft über die Dokument-ID)
    [System.Text.Json.Serialization.JsonIgnore]
    public string StoredPath { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    public Guid UploadedByUserId { get; set; }
    /// <summary>Lizenz (SPDX-Kennung); ohne Lizenz geht das Dokument nicht an Location-Hubs.</summary>
    public string? License { get; set; }
    public string? Author { get; set; }
    public bool AiGenerated { get; set; }
}
