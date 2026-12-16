using LarpArt.Localization;

namespace LarpArt.Api.Services;

/// <summary>
/// Einwilligung in die Verarbeitung von Gesundheitsdaten (Art. 9 Abs. 2 lit. a DSGVO) am Feld „Wichtige Informationen“ der
/// Anmeldung. Der Betreiber schaltet sie unter Einstellungen → Rechtliches ein (SiteSettings.HealthConsentEnabled). Dann nimmt
/// die öffentliche Anmeldung Angaben in diesem Feld nur mit angekreuzter Einwilligung an und speichert Zeitpunkt und Wortlaut
/// an der Anmeldung (Nachweis nach Art. 7 Abs. 1 DSGVO). Den Wortlaut ändert der Betreiber unter Einstellungen → Sprachen &amp; Texte.
/// </summary>
public static class HealthConsent
{
    public const string TextKey = "registrations.healthConsent.text";
    public const string ErrorCode = "health_consent_required";

    /// <summary>Wortlaut in der Sprache des Aufrufs, so wie ihn das Formular zeigt.</summary>
    public static string Text() => L.T(TextKey);

    /// <summary>Braucht diese Anmeldung die Einwilligung? Nur mit Angaben im Feld; die Orga (Schnellanmeldung) holt sie selbst ein.</summary>
    public static bool Needed(bool enabled, bool staff, string? importantInfo) =>
        enabled && !staff && !string.IsNullOrWhiteSpace(importantInfo);
}
