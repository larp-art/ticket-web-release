using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Services;

// Antwort, wenn jemand auf eine Mail wartet, die nicht verschickt werden konnte. Öffentlich ohne Einzelheiten zum Mailserver,
// im Adminbereich mit der Meldung des Versands (EmailSendException.Message). Nicht bei Abläufen, die verbergen, ob es ein Konto
// oder eine Buchung gibt ("Passwort vergessen", "Code vergessen").
public static class MailFailed
{
    public const string Code = "mail_failed";

    public const string PublicMessage =
        "Die E-Mail konnte nicht verschickt werden. Bitte versuche es später noch einmal oder wende dich an die Orga.";

    public static IActionResult Result(string error = PublicMessage) =>
        new ObjectResult(new { error, code = Code }) { StatusCode = StatusCodes.Status503ServiceUnavailable };
}
