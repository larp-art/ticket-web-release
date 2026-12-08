using System.Net;
using LarpArt.Localization;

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
        <p>{L.T("mail.common.greeting", ("firstName", WebUtility.HtmlEncode(firstName)))}</p>
        <p>{L.T("mail.emailChange.confirmText")}</p>
        <p><a href="{WebUtility.HtmlEncode(confirmLink)}">{WebUtility.HtmlEncode(confirmLink)}</a></p>
        <p>{L.T("mail.emailChange.confirmValidity")}</p>
        """;

    /// <summary>Hinweis an die BISHERIGE Adresse — damit die Inhaberin merkt, wenn jemand anderes mit
    /// ihrem Passwort die Adresse umstellen will. Die neue Adresse wird nur maskiert genannt.</summary>
    public static string BuildNoticeHtml(string? firstName, string newEmail) => $"""
        <p>{L.T("mail.common.greeting", ("firstName", WebUtility.HtmlEncode(firstName)))}</p>
        <p>{L.T("mail.emailChange.noticeText", ("email", WebUtility.HtmlEncode(Mask(newEmail))))}</p>
        <p>{L.T("mail.emailChange.noticeWarning")}</p>
        """;

    /// <summary>"anna.beispiel@example.org" → "a***@example.org".</summary>
    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        if (at <= 0) return "***";
        return $"{email[0]}***{email[at..]}";
    }
}
