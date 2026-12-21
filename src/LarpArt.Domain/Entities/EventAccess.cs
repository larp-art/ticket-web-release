namespace LarpArt.Domain.Entities;

/// <summary>Was jemand in einer einzelnen Veranstaltung darf (Freigabeliste). Jede Freigabe schließt <see cref="View"/> ein.</summary>
[Flags]
public enum EventRights
{
    None = 0,
    /// <summary>Veranstaltung, Einstellungen und Auslastung ansehen, ohne Personendaten</summary>
    View = 1,
    /// <summary>Veranstaltung bearbeiten und veröffentlichen</summary>
    Edit = 2,
    /// <summary>Anmeldungen sehen und verwalten</summary>
    Tickets = 4,
    /// <summary>Bewerbungen sehen und entscheiden</summary>
    Applications = 8,
    /// <summary>Anmeldungen sehen, Zahlungen erfassen</summary>
    Payments = 16,
    /// <summary>Spielerverteilung, Lagergruppen und Pläne</summary>
    Distribution = 32,
    /// <summary>Infomails an die Teilnehmenden der Veranstaltung</summary>
    Infomails = 64,
    CheckIn = 128,
    /// <summary>Eventadmin: alle Rechte und die Freigabeliste selbst</summary>
    Admin = 256,

    All = View | Edit | Tickets | Applications | Payments | Distribution | Infomails | CheckIn | Admin,
}

/// <summary>Eintrag der Freigabeliste einer Veranstaltung: gilt entweder für ein Konto oder für alle mit einer Rolle.</summary>
public class EventAccess
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public Guid? UserId { get; set; }
    public string? RoleName { get; set; }
    public EventRights Rights { get; set; }
    public Guid? GrantedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Wirksame Rechte: ansehen gehört immer dazu, ein Eventadmin hat alle.</summary>
    public static EventRights Effective(EventRights stored) =>
        stored.HasFlag(EventRights.Admin) ? EventRights.All : stored & EventRights.All | EventRights.View;
}

/// <summary>Für welche Veranstaltungen eine Rolle zuständig ist (<see cref="RoleConfig.EventScope"/>).</summary>
public static class EventScopes
{
    /// <summary>Alle Veranstaltungen: Die Rechte der Rolle gelten überall.</summary>
    public const string All = "All";
    /// <summary>Veranstaltungen der Rolle: Was jemand mit dieser Rolle anlegt, wird für die ganze Rolle freigegeben.</summary>
    public const string Role = "Role";
    /// <summary>Nur eigene und ausdrücklich freigegebene Veranstaltungen</summary>
    public const string Own = "Own";
    public static bool IsValid(string? scope) => scope is All or Role or Own;
}
