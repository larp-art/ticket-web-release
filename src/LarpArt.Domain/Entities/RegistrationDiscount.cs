namespace LarpArt.Domain.Entities;

// Ein Rabatt, der auf einer Anmeldung liegt. Bezeichnung und Betrag werden beim Ankreuzen festgeschrieben, damit spätere
// Änderungen an der Rabattoption bestehende Anmeldungen nicht verändern. Die Summe steht zusätzlich in
// Registration.DiscountAmount/DiscountLabel (dort rechnen Mails, Zahlungsaufforderungen und Finanzen).
public class RegistrationDiscount
{
    public Guid Id { get; set; }
    public Guid RegistrationId { get; set; }
    // null, wenn die Rabattoption inzwischen gelöscht wurde (der Rabatt bleibt auf der Anmeldung)
    public Guid? DiscountOptionId { get; set; }
    public string Label { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    // Begründung bei "für Rabatt bewerben"
    public string? Reason { get; set; }
    // Eingelöster Rabattcode, wenn die Option nur per Code freigeschaltet war (für die Ticketverwaltung)
    public string? Code { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
