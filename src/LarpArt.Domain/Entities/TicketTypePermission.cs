namespace LarpArt.Domain.Entities;

public class TicketTypePermission
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // EventParticipantCategory.Id
    public Guid CategoryId { get; set; }

    // RoleName aus AspNetRoles
    public string RoleName { get; set; } = string.Empty;

    // Einzelne Berechtigungsstufen
    public bool CanView { get; set; }
    public bool CanConfirm { get; set; }
    public bool CanManageApplications { get; set; }
    public bool CanMarkPaid { get; set; }
    public bool CanCancel { get; set; }
    // Diese Ticketart am Einlass einchecken (inkl. Bezahlen vor Ort) — so entstehen die "Stapel" der Check-In-App
    public bool CanCheckIn { get; set; }
    public bool CanDoAll { get; set; }   // überschreibt alle obigen
}
