namespace LarpArt.Domain.Entities;

// Interne Sperrliste der Orga. Wer darauf steht, merkt bei der Anmeldung nichts — die Buchung läuft normal durch,
// im Ticketkontingent wird sie aber als "Blacklist prüfen!" markiert (Abgleich in BlacklistMatcher, beim Lesen,
// damit auch Anmeldungen von vor dem Eintrag markiert werden). Pflege nur Admin (BlacklistController).
public class BlacklistEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    // Optional; Treffer per E-Mail gelten auch bei anderem Namen
    public string? Email { get; set; }
    // Optional, nur das Datum zählt. Gesetzt: Namenstreffer nur bei gleichem Geburtsdatum (weniger Verwechslungen).
    public DateTime? BirthDate { get; set; }
    // Interne Begründung — nur für Admins sichtbar, nie in Mails oder öffentlichen Ansichten
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}
