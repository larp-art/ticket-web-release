namespace LarpArt.Domain.Entities;

/// <summary>Lagergruppe einer Veranstaltung: fasst Gruppen zusammen, mit Farbe und Symbol oder Bild für die Spielerverteilung.</summary>
public class CampGroup
{
    public const int MaxNameLength = 120;

    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    /// <summary>Farbcode #rrggbb</summary>
    public string Color { get; set; } = "#4466ff";
    /// <summary>Name eines eingebauten Symbols (frontend/src/utils/campSymbols.ts) oder null</summary>
    public string? Symbol { get; set; }
    /// <summary>Eigenes Wappen/Bild, hat Vorrang vor dem Symbol</summary>
    public string? ImageUrl { get; set; }
    public int SortOrder { get; set; }
    public ICollection<CampGroupMember> Members { get; set; } = [];
}

/// <summary>
/// Gruppe, die zu einer Lagergruppe gehört. Bewusst der Name und kein Verweis auf <see cref="PlayerGroup"/>: Wird eine Gruppe
/// aus der Gruppenliste gelöscht, bleiben Tickets und Lagergruppen, wie sie sind. Je Veranstaltung nur in einer Lagergruppe.
/// </summary>
public class CampGroupMember
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Guid CampGroupId { get; set; }
    public CampGroup CampGroup { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string NameKey { get; set; } = string.Empty;
}
