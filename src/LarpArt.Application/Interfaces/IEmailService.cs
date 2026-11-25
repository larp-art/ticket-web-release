namespace LarpArt.Application.Interfaces;

public interface IEmailService
{
    // registrationId = Anmeldung, zu der die Mail gehört: nur deren Ticketkennung wird als Bild angehängt (cid:ticketcode-…)
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default, Guid? registrationId = null);
}
