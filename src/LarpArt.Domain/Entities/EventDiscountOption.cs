namespace LarpArt.Domain.Entities;

// Eine Rabattoption einer Veranstaltung (z.B. "Vereinsmitglied", "Helfer"). Eine Veranstaltung kann mehrere haben,
// Teilnehmende dürfen mehrere ankreuzen — die Beträge addieren sich (Endpreis nie unter 0 €, siehe RegistrationPricing).
public class EventDiscountOption
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public string Label { get; set; } = string.Empty;
    // Betrag für alle Ticketarten (ohne PerCategory)
    public decimal? Amount { get; set; }
    // Betrag je Ticketart statt für alle: CategoryAmountsJson = {"<Ticketart-Id>": Betrag}
    public bool PerCategory { get; set; }
    public string? CategoryAmountsJson { get; set; }
    // "Für Rabatt bewerben": Wer ihn ankreuzt, muss eine Begründung angeben. Der Rabatt gilt sofort,
    // die Orga sieht die Begründung in der Ticketverwaltung und kann ihn dort wieder entfernen.
    public bool RequiresReason { get; set; }
    // Nur für Personen, die beim Anmelden mit ihrem Konto eingeloggt sind
    public bool RequiresLogin { get; set; }
    // Nur für Konten mit mindestens einer dieser Rollen (JSON-Liste der Rollennamen, leer/null = alle).
    // Setzt eine Anmeldung mit Konto voraus.
    public string? AllowedRolesJson { get; set; }
    // Rabattcode (getrimmt, in Großbuchstaben): Ist er gesetzt, bleibt die Option im Anmeldeformular unsichtbar, bis jemand
    // den Code eingibt (siehe DiscountRules). Der Code verlässt den Server nur in der Admin-Ansicht.
    public string? Code { get; set; }
    // Nur mit Code: höchstens so viele aktive Anmeldungen mit diesem Rabatt (null = unbegrenzt)
    public int? MaxRedemptions { get; set; }
    // Nur mit Code: einlösbar bis einschließlich dieses Tages (deutsche Zeit), null = unbefristet
    public DateTime? CodeValidUntil { get; set; }
    public int SortOrder { get; set; }
}
