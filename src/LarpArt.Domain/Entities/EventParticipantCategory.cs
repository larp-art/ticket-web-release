namespace LarpArt.Domain.Entities;

public class EventParticipantCategory
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? Count { get; set; }
    public decimal? Price { get; set; }
    public int SortOrder { get; set; }
    public bool HasOnSitePaymentSurcharge { get; set; }
    public decimal? OnSitePaymentSurchargeAmount { get; set; }
    public decimal? DepositAmount { get; set; }
    // Nur wirksam mit Event.LateFeePerCategory (Rabatte je Ticketart: EventDiscountOption.CategoryAmountsJson)
    public decimal? LateFeeAmount { get; set; }
    // Beschriftung einer Zusatzfrage im Anmeldeformular für diese Kategorie (z.B. "Zeltmaße",
    // "Zimmerwunsch") — leer/null = keine Zusatzfrage für diese Kategorie. Siehe Feature-Flag
    // "ParticipantCategorySpecificInfo".
    public string? InfoPrompt { get; set; }
    // Nur wirksam, wenn Event.ModuleConfigJson["perCategoryPaymentRecipients"] aktiviert ist —
    // sonst gilt für jede Kategorie der globale SiteSettings.DefaultPaymentRecipientId.
    public Guid? PaymentRecipientId { get; set; }
    // PayPal-Empfänger dieser Ticketart (PayPalRecipient), ebenfalls nur mit "perCategoryPaymentRecipients";
    // null = PayPal-Empfänger der Veranstaltung (siehe PayPalRecipients.ResolveAsync)
    public Guid? PayPalRecipientId { get; set; }
    // Zahlungsarten der Veranstaltung für diese Ticketart abschalten (ebenfalls nur mit "perCategoryPaymentRecipients"):
    // NoBankTransfer = nur PayPal, NoPayPal = nur Überweisung. Beides zugleich lässt der Event-Editor nicht zu.
    public bool NoBankTransfer { get; set; }
    public bool NoPayPal { get; set; }
}
