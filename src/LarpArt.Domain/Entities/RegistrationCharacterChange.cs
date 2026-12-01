namespace LarpArt.Domain.Entities;

/// <summary>
/// Verlauf der Charakterdaten einer Anmeldung: je geändertem Feld ein Eintrag. Was zusammen gespeichert wurde, hat denselben Zeitpunkt.
/// </summary>
public class RegistrationCharacterChange
{
    public Guid Id { get; set; }
    public Guid RegistrationId { get; set; }
    public DateTime ChangedAt { get; set; }
    /// <summary>Von der teilnehmenden Person selbst geändert (Ticket), sonst von der Orga (<see cref="ChangedBy"/>).</summary>
    public bool ByParticipant { get; set; }
    public string? ChangedBy { get; set; }
    /// <summary>type, name, group, description, assignedGroup, application (Status der Bewerbung) oder reviewNote.</summary>
    public string Field { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}
