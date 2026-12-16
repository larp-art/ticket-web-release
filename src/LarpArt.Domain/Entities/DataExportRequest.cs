namespace LarpArt.Domain.Entities;

// DSGVO-Auskunft, die Teilnehmende auf "Meine Buchung" angefordert haben (siehe PersonalDataExport). Der Export geht nicht
// direkt an den Browser, weil der Zugangscode-Link weitergegeben werden kann, sondern als einmaliger Download-Link an die
// Adresse der Anmeldung. Gespeichert wird nur der SHA-256-Hash des Tokens; das Token selbst steht nur in der verschickten Mail.
public class DataExportRequest
{
    public const int ValidHours = 24;
    // Höchstens eine Anforderung je Adresse in diesem Zeitraum
    public const int CooldownMinutes = 60;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public Guid? RegistrationId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    // Einmalig: nach dem ersten Herunterladen ist der Link verbraucht
    public DateTime? DownloadedAt { get; set; }
}
