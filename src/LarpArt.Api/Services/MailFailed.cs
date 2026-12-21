using LarpArt.Localization;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Services;

// Antwort, wenn jemand auf eine Mail wartet, die nicht verschickt werden konnte. Öffentlich ohne Einzelheiten zum Mailserver,
// im Adminbereich mit der Meldung des Versands (EmailSendException.Message). Nicht bei Abläufen, die verbergen, ob es ein Konto
// oder eine Buchung gibt ("Passwort vergessen", "Code vergessen").
public static class MailFailed
{
    public const string Code = "mail_failed";

    public static string PublicMessage => L.T("mailsystem.outbox.publicFailure");

    // error null = die öffentliche Meldung
    public static IActionResult Result(string? error = null) =>
        new ObjectResult(new { error = error ?? PublicMessage, code = Code }) { StatusCode = StatusCodes.Status503ServiceUnavailable };
}
