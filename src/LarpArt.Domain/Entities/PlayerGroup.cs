using System.Text;
using System.Text.RegularExpressions;

namespace LarpArt.Domain.Entities;

/// <summary>
/// Eintrag der Gruppenliste (gilt für die ganze Instanz): Vorschläge im Anmeldeformular und in der Ticketverwaltung. Neue Namen
/// kommen von selbst dazu. Die Tickets speichern den Gruppennamen als Text und verweisen nicht auf die Liste, ein gelöschter
/// Eintrag ändert deshalb kein Ticket.
/// </summary>
public partial class PlayerGroup
{
    public const int MaxNameLength = 120;

    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Vergleichsform des Namens (siehe <see cref="Key"/>), eindeutig. null nur bei Einträgen, die die Migration aus
    /// den Tickets übernommen hat — die bekommen sie beim nächsten Start.</summary>
    public string? NameKey { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Anzeigeform: ohne Leerzeichen am Rand, mehrere hintereinander zu einem zusammengefasst.</summary>
    public static string Clean(string? name) => Spaces().Replace(name?.Trim() ?? "", " ");

    /// <summary>Vergleichsform: wie <see cref="Clean"/>, Groß- und Kleinschreibung egal ("Die  Wölfe" = "die wölfe").</summary>
    public static string Key(string? name) => Clean(name).Normalize(NormalizationForm.FormC).ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
