using LarpArt.Domain.Entities;

namespace LarpArt.Localization;

/// <summary>
/// Titel und Beschreibung einer Veranstaltung in der laufenden Sprache, für Nachrichten und Feeds: auf Englisch die eigenen
/// englischen Felder (TitleEn, DescriptionEn), sonst die Übersetzung aus den eigenen Inhalten (L.Content), sonst das Original.
/// </summary>
public static class EventText
{
    public static string Title(Event ev) => Pick(ev.TitleEn, ev.Title);

    public static string Subtitle(Event ev) => Pick(ev.SubtitleEn, ev.Subtitle);

    public static string Description(Event ev) => Pick(ev.DescriptionEn, ev.Description);

    static string Pick(string? english, string? original) =>
        L.Language == Languages.English && !string.IsNullOrWhiteSpace(english) ? english : L.Content(original);
}
