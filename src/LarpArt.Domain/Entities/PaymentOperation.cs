namespace LarpArt.Domain.Entities;

// Vorgangskennung einer erfassten Zahlung (RegistrationsController.RecordPayment mit operationId, z. B. vom Bankabgleich):
// Dieselbe Kennung bucht nur einmal. Id = operationId. Bewusst ohne Fremdschlüssel auf die Anmeldung: Der Eintrag blockiert
// kein Löschen, und die Kennung bleibt danach bekannt (sonst würde der Vorgang für nicht gebucht gehalten).
public class PaymentOperation
{
    public Guid Id { get; set; }
    public Guid RegistrationId { get; set; }
    // Gebuchter Betrag, negativ bei einer Rücknahme
    public decimal Amount { get; set; }
    // Herkunft der Zahlung, wenn sie nicht von Hand erfasst wurde (z. B. "Stripe pi_…"). null = ohne Angabe.
    public const int MaxNoteLength = 200;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
