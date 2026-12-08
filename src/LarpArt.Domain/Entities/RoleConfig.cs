namespace LarpArt.Domain.Entities;

public class RoleConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string RoleName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsBuiltIn { get; set; }

    // Zuständig für welche Veranstaltungen (EventScopes). Bei "Role" und "Own" zählen in Veranstaltungen nur die Rechte aus
    // der Freigabeliste (EventAccess), die Rechte dieser Rolle für Veranstaltungen dann nicht. Siehe PermissionService.
    public string EventScope { get; set; } = EventScopes.All;
    // Veranstaltungen anlegen (auch bei eingeschränkter Zuständigkeit); wer anlegt, wird dort Eventadmin
    public bool CanCreateEvents { get; set; }

    // Gelten global für ALLE Ticketarten
    public bool CanViewAll { get; set; }                 // alle Anmeldungen sehen
    public bool CanManageAllRegistrations { get; set; }  // Bestätigen + Stornieren für alle
    public bool CanManageAllApplications { get; set; }   // Bewerbungen für alle
    public bool CanManageAllPayments { get; set; }       // Bezahlt für alle

    // Modulberechtigungen
    public bool CanManageDistribution { get; set; }
    public bool CanEditLocations { get; set; }
    public bool CanEditEvents { get; set; }
    public bool CanEditPaymentRecipients { get; set; }
    public bool CanEditPages { get; set; }
    // Zugang zum Orga-Bereich (/orga: Themenbereiche, Plot, Rollen …), Policy "Orga"
    public bool CanAccessOrga { get; set; }
    // Finanzen im Orga-Bereich (Budgets, Buchungen, Einnahmen aus Anmeldungen), Policy "OrgaFinance"
    public bool CanManageOrgaFinance { get; set; }

    // Check-In-App (API v2): App nutzen und Geräte für Veranstaltungen einrichten
    public bool CanUseCheckInApp { get; set; }
    // Alle Ticketarten einchecken — sonst nur die über TicketTypePermission.CanCheckIn freigegebenen ("Stapel")
    public bool CanCheckInAll { get; set; }
    // Zurückgehaltene Offline-Änderungen (Konflikte) prüfen und auflösen
    public bool CanResolveCheckInConflicts { get; set; }
    // Check-In-Key-User: in der App Kiosk-Modus schalten, im Kiosk beenden, Gerät zurücksetzen
    public bool CanManageCheckInDevice { get; set; }

    // Infomails: Vorlagen anlegen und bearbeiten, Testmail an sich selbst (Policy "Infomails").
    // Löschen und Versand an Teilnehmende bleiben Admin vorbehalten.
    public bool CanManageInfomails { get; set; }

    // Zugangscode (CryptCode) der Anmeldungen sehen — Schlüssel zu "Meine Buchung" (Stornieren, Übertragen).
    // Vorbelegt nur für EventManager; Admin immer. Siehe CryptCodeAccess.
    public bool CanSeeAccessCode { get; set; }

    // Dashboard (/admin) sehen — der Einstieg ins Backend, auch für eigene Rollen (z.B. Plot-Team mit Infomails).
    // Vorbelegt für die eingebauten Admin-Rollen außer CheckIn; Admin immer.
    public bool CanSeeDashboard { get; set; }
}
