namespace LarpArt.Api.Services;

// Hilfsfunktionen für "Passwort vergessen"/"Passwort zurücksetzen" (AuthController).
//
// Hintergrund (Sicherheitsfix): UserManager.FindByEmailAsync sucht über die NORMALISIERTE Adresse
// (ToUpperInvariant). Unicode-Zeichen wie das lange "ſ" (U+017F) können dabei zu einem normalen Buchstaben
// werden — eine vom Angreifer eingetippte Adresse "ſupport@example.org" findet so das Konto
// "support@example.org". Das punktlose "ı" (U+0131) bleibt in .NET unverändert, auch unter Linux.
// Früher ging die Reset-Mail samt Link dann an die EINGETIPPTE Adresse (also an das Postfach des
// Angreifers) → Kontoübernahme. Deshalb: Mail und Link immer an/mit der GESPEICHERTEN Adresse
// (user.Email), und beim Zurücksetzen muss die mitgeschickte Adresse exakt (ordinal, nur Groß-/
// Kleinschreibung egal) der gespeicherten entsprechen.
public static class PasswordResetMail
{
    /// <summary>True, wenn die vom Client übermittelte Adresse (nach Trim) der gespeicherten
    /// Adresse entspricht — ordinaler Vergleich ohne Groß-/Kleinschreibung, also KEINE
    /// Unicode-Normalisierung (anders als Identitys NormalizedEmail).</summary>
    public static bool MatchesStoredEmail(string? providedEmail, string? storedEmail)
    {
        if (string.IsNullOrWhiteSpace(providedEmail) || string.IsNullOrWhiteSpace(storedEmail))
            return false;
        return string.Equals(providedEmail.Trim(), storedEmail.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Dieselbe Adresse in der anderen Gmail-Schreibweise (gmail.com/googlemail.com), sonst null.
    /// Google stellt beide ins selbe Postfach. Nur als Rückfall nutzen, wenn die eingetippte Adresse selbst
    /// kein Konto trifft: Es kann für beide Schreibweisen ein eigenes Konto geben.</summary>
    public static string? AlternateGmailAddress(string email)
    {
        var at = email.LastIndexOf('@');
        if (at < 0) return null;
        var domain = email[(at + 1)..];
        if (domain.Equals("googlemail.com", StringComparison.OrdinalIgnoreCase)) return email[..at] + "@gmail.com";
        if (domain.Equals("gmail.com", StringComparison.OrdinalIgnoreCase)) return email[..at] + "@googlemail.com";
        return null;
    }

    /// <summary>Reset-Link immer mit der gespeicherten Adresse (user.Email) bauen, nie mit der
    /// eingetippten.</summary>
    public static string BuildResetLink(string? siteUrl, string storedEmail, string token)
    {
        var baseUrl = siteUrl?.TrimEnd('/') ?? "";
        return $"{baseUrl}/reset-password?email={Uri.EscapeDataString(storedEmail)}&token={Uri.EscapeDataString(token)}";
    }
}
