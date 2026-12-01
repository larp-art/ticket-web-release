using System.Net;

namespace LarpArt.Api.Services;

// Hilfsfunktionen für "E-Mail-Adresse ändern" (AuthController.UpdateMe/ConfirmEmailChange).
//
// Hintergrund (Sicherheitsfix): Früher setzte PUT /api/auth/me die neue Adresse sofort, ohne Passwort
// und ohne Bestätigung, und gab direkt ein neues Token damit aus. Wer kurz an ein Token kam (XSS,
// fremder Rechner), stellte die Adresse auf ein eigenes Postfach um und übernahm das Konto dann per
// "Passwort vergessen" dauerhaft. Addons, die Einladungen/Freigaben per E-Mail-Claim zuordnen
// (Planer, PnP-Display), ließen sich so außerdem auf fremde, noch nicht registrierte Adressen umbiegen.
// Jetzt: aktuelles Passwort nötig, und die Adresse wird erst geändert, wenn der Link aus der Mail an
// die NEUE Adresse geöffnet wurde (Identity-ChangeEmail-Token, an genau diese Adresse gebunden).
public static class EmailChangeMail
{
    public static string BuildConfirmLink(string? siteUrl, Guid userId, string newEmail, string token)
    {
        var baseUrl = siteUrl?.TrimEnd('/') ?? "";
        return $"{baseUrl}/confirm-email-change?userId={userId}&email={Uri.EscapeDataString(newEmail)}&token={Uri.EscapeDataString(token)}";
    }

    public static string BuildConfirmHtml(string? firstName, string confirmLink) => $"""
        <p>Hallo {WebUtility.HtmlEncode(firstName)},</p>
        <p>für dein Konto wurde diese E-Mail-Adresse als neue Anmeldeadresse eingetragen. Bitte bestätige die Änderung über den folgenden Link:</p>
        <p><a href="{WebUtility.HtmlEncode(confirmLink)}">{WebUtility.HtmlEncode(confirmLink)}</a></p>
        <p>Der Link ist 24 Stunden gültig. Bis zur Bestätigung bleibt deine bisherige Adresse aktiv. Falls du diese Änderung nicht angefordert hast, ignoriere diese E-Mail.</p>
        """;

    /// <summary>Hinweis an die BISHERIGE Adresse — damit die Inhaberin merkt, wenn jemand anderes mit
    /// ihrem Passwort die Adresse umstellen will. Die neue Adresse wird nur maskiert genannt.</summary>
    public static string BuildNoticeHtml(string? firstName, string newEmail) => $"""
        <p>Hallo {WebUtility.HtmlEncode(firstName)},</p>
        <p>für dein Konto wurde eine Änderung der E-Mail-Adresse auf <strong>{WebUtility.HtmlEncode(Mask(newEmail))}</strong> angefordert. Die Änderung wird erst wirksam, wenn sie über den Link an die neue Adresse bestätigt wird.</p>
        <p>Falls du das nicht warst, ändere bitte sofort dein Passwort — jemand kennt es.</p>
        """;

    /// <summary>"anna.beispiel@example.org" → "a***@example.org".</summary>
    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        if (at <= 0) return "***";
        return $"{email[0]}***{email[at..]}";
    }
}
