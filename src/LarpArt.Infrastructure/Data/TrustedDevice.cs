namespace LarpArt.Infrastructure.Data;

/// <summary>
/// Ein Browser oder Gerät, auf dem sich ein Konto mit Zwei-Faktor-Anmeldung "30 Tage merken" ausgesucht hat. Dort reicht bis
/// <see cref="ExpiresAt"/> das Passwort. Gespeichert wird nur der SHA-256-Hash des Geräte-Tokens, das Token selbst liegt nur
/// im Browser (localStorage) bzw. in der Check-In-App.
/// </summary>
public class TrustedDevice
{
    public const int MaxLabelLength = 120;

    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public ApplicationUser? User { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    /// <summary>Kurzbeschreibung aus dem User-Agent, z. B. "Firefox unter Windows" — nur zur Anzeige im Konto.</summary>
    public string? Label { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime LastUsedAt { get; set; } = DateTime.UtcNow;
}
