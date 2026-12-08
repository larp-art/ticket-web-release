namespace LarpArt.Application.Interfaces;

public interface IEmailOutboxService
{
    // Legt die Mail in den Postausgang und verschickt sie mit sendImmediately gleich. Ein Versandfehler wirft nicht (die
    // Anmeldung, Zahlung … gilt trotzdem), er kommt als Rückgabe und steht im Postausgang; null = alles gut.
    // noResend: Scheitert der Versand, lässt sich die Mail nicht erneut einreihen. Für Anmeldecodes und Links, die verfallen,
    // und für Mails, bei denen die auslösende Person den Fehler sieht und es selbst noch einmal versucht (sonst ginge sie doppelt raus).
    Task<EmailSendException?> QueueAsync(string to, string subject, string htmlBody, string label, Guid? registrationId = null, string? emailType = null, bool sendImmediately = false, CancellationToken ct = default, bool noResend = false);
    Task<int> GetPendingCountAsync(CancellationToken ct = default);
}
