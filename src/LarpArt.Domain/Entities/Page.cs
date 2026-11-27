using LarpArt.Domain.Enums;

namespace LarpArt.Domain.Entities;

public class Page
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? TitleEn { get; set; }
    public PageLayout Layout { get; set; } = PageLayout.Stage;
    public PageClass PageClass { get; set; } = PageClass.Main;
    public string? HeroImageUrl { get; set; }
    // Verschiebt den sichtbaren Bildausschnitt im Bühnen-Layout vertikal (object-position),
    // damit der wichtige Bildinhalt nicht vom festen Zuschnitt abgeschnitten wird.
    // Negativ = Ausschnitt weiter oben im Bild, positiv = weiter unten.
    public int HeroImageOffsetY { get; set; }
    public string? Content { get; set; }
    public string? ContentEn { get; set; }
    public bool IsPublished { get; set; }
    public bool ShowInNav { get; set; }
    // Unabhängig von ShowInNav — eine Seite kann im Footer verlinkt sein, ohne im
    // Hauptmenü zu erscheinen (typisch für Impressum/Datenschutz/Kontakt), oder beides.
    public bool ShowInFooter { get; set; }
    public string? NavUrl { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
