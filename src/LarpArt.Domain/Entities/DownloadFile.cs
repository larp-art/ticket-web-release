namespace LarpArt.Domain.Entities;

// Datei in der Download-Mediathek für Besucher:innen (Regelwerke, Formulare, Packlisten …) —
// getrennt von der Bild-Mediathek für Seiten/Widgets. Die Datei liegt unter einem zufälligen
// Namen im Upload-Volume (Unterordner "_downloads") und wird nur über
// GET /api/downloads/{id}/file ausgeliefert, solange sie veröffentlicht ist — mit dem
// ursprünglichen Dateinamen.
public class DownloadFile
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    // Freitext, gruppiert die öffentliche Liste (z.B. "Regelwerke", "Formulare").
    public string Category { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string StoredName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long FileSizeBytes { get; set; }
    public bool IsPublished { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
