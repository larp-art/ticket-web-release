namespace LarpArt.Domain.Entities;

// Versandprotokoll der Erinnerungen vor dem Ende einer Preisstufe: je Anmeldung und Stufe höchstens eine Mail
// (eindeutiger Index RegistrationId + StageId, siehe PaymentStageReminderWorker).
public class PaymentStageReminderLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RegistrationId { get; set; }
    public Guid StageId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
