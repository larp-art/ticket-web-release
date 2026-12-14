using Microsoft.AspNetCore.StaticFiles;

namespace LarpArt.Api.Services;

// Dokumente einer Location (Verträge, Grundrisse, Bilder): feste Liste von Dateitypen, kein HTML/SVG — solche Dateien
// könnten im Browser Skript ausführen. Der Inhaltstyp kommt aus der Endung, nie vom Absender.
public static class LocationDocumentRules
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp",
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".odt", ".ods", ".odp", ".rtf", ".txt", ".csv",
        ".dwg", ".dxf",
    };
    private static readonly FileExtensionContentTypeProvider Types = new();

    public static bool IsAllowed(string? fileName) => Allowed.Contains(Path.GetExtension(fileName ?? ""));

    public static string ContentType(string? fileName) =>
        IsAllowed(fileName) && Types.TryGetContentType(fileName!, out var type) ? type : "application/octet-stream";
}
