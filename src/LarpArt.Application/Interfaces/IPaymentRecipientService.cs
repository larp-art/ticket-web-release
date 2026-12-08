namespace LarpArt.Application.Interfaces;

public interface IPaymentRecipientService
{
    // Baut die für den Mailversand nötigen Zahlungsdaten aus dem Text-Template
    // (SiteSettings.PaymentRequestTemplateJson) und einem Zahlungsempfänger zusammen. Reihenfolge
    // (jeweils nur falls gesetzt, sonst gilt die vorherige Stufe weiter): globaler Standard-
    // Empfänger -> Event.PaymentRecipientId -> EventParticipantCategory.PaymentRecipientId (nur
    // wenn das Event "verschiedene Zahlungsempfänger pro Kategorie" aktiviert hat). Gibt null
    // zurück, wenn kein Text-Template, kein Empfänger oder keine IBAN hinterlegt ist — dann wird
    // keine Zahlungsaufforderung versendet.
    // Bietet die Veranstaltung PayPal an (Event.AllowPayPal), kommt der PayPal.Me-Name dazu; ohne Überweisung
    // (Event.AllowBankTransfer) fehlen die Kontodaten. Ohne IBAN und ohne PayPal: null.
    Task<PaymentRequestData?> BuildPaymentRequestDataAsync(Guid? categoryId = null, CancellationToken ct = default);

    // Wie oben, die Veranstaltung ist aber auch ohne Kategorie bekannt (Testmail "Max Mustermann").
    Task<PaymentRequestData?> BuildPaymentRequestDataForEventAsync(Guid eventId, Guid? categoryId, CancellationToken ct = default);
}
