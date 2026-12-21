namespace LarpArt.Application.Interfaces;

public interface IEmailService
{
    // Kommt ohne Fehler zurück, wenn der Mailserver die Mail angenommen hat, sonst EmailSendException. ct bricht nur vor der
    // Übergabe ab, nie mittendrin (sonst wäre unklar, ob die Mail raus ist). Wer verschickt, nimmt EmailOutboxDelivery.
    // registrationId = Anmeldung, zu der die Mail gehört: nur deren Ticketkennung wird als Bild angehängt (cid:ticketcode-…)
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default, Guid? registrationId = null);
}

public enum EmailFailure
{
    // Nicht eingerichtet oder der Mailserver ist nicht nutzbar: betrifft auch alle anderen Mails
    Server,
    // Nur diese Mail, z. B. die Empfängeradresse
    Message,
    // Abgerissen während der Übergabe: Ob die Mail angenommen wurde, ist unbekannt. Nie von selbst wiederholen.
    Unclear,
}

/// <summary>Eine Mail wurde nicht verschickt. Message ist für den Postausgang gedacht: verständlich und ohne Zugangsdaten.</summary>
public sealed class EmailSendException(EmailFailure kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public EmailFailure Kind { get; } = kind;
}
