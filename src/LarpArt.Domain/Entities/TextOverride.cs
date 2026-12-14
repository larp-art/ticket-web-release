namespace LarpArt.Domain.Entities;

/// <summary>
/// Angepasster Text der Instanz (Einstellungen → Texte): ersetzt in einer Sprache den mitgelieferten Text zu einem Schlüssel.
/// Für eigene Sprachen (nicht mitgeliefert) sind das die Übersetzungen selbst.
/// </summary>
public class TextOverride
{
    /// <summary>Texte der Oberfläche (Schlüssel aus frontend/src/i18n/locales).</summary>
    public const string AreaUi = "ui";
    /// <summary>Texte des Servers: Meldungen, E-Mails, Exporte (Schlüssel aus LarpArt.Localization.TextCatalog).</summary>
    public const string AreaServer = "server";

    public const int MaxKeyLength = 300, MaxValueLength = 20000;

    public Guid Id { get; set; }
    public string Area { get; set; } = AreaUi;
    public string Language { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public static bool IsValidArea(string? area) => area is AreaUi or AreaServer;
}

/// <summary>
/// Übersetzung eines selbst gepflegten Inhalts (Ticketart, Feldname, Auswahlmöglichkeit, Vorlagentext …). Gesucht wird über
/// den Ausgangstext, nicht über die Stelle: Derselbe Text ist überall gleich übersetzt, und jedes Textfeld ist übersetzbar,
/// ohne dass es eine eigene Spalte je Sprache braucht. Ändert jemand den Ausgangstext, passt die Übersetzung nicht mehr und
/// steht in den Einstellungen als verwaist.
/// </summary>
public class ContentTranslation
{
    public const int MaxLength = 100000;

    public Guid Id { get; set; }
    public string Language { get; set; } = string.Empty;
    /// <summary>SHA-256 des Ausgangstexts (TextCatalog.ContentKey), hexadezimal: für den eindeutigen Index, den es über beliebig langen Text nicht gibt.</summary>
    public string SourceHash { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public static string HashOf(string source) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(LarpArt.Localization.TextCatalog.ContentKey(source))));
}
