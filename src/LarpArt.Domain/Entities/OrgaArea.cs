namespace LarpArt.Domain.Entities;

// Themenbereich im Orga-Bereich (/orga) — erscheint als Widget auf dem Orga-Dashboard.
// Kind bestimmt Darstellung und Vorschläge: "generic" (freie Sammlung), "plot" (Plot: …,
// optimiert für Texte, Planer-Boards, Flowcharts), "roles" (Rollen: …, optimiert für Charaktere).
// Weitere Arten (z.B. "finance") kommen in späteren Ausbaustufen dazu.
public class OrgaArea
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = "generic";
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    // Paletten-Schlüssel für die Akzentfarbe des Widgets (z.B. "blue"), null = Standard.
    public string? Color { get; set; }
    public int SortOrder { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<OrgaAreaEvent> Events { get; set; } = [];
    public ICollection<OrgaItem> Items { get; set; } = [];
}

// Zuordnung Themenbereich ↔ Veranstaltung (n:m) — für den Event-Filter auf dem Dashboard.
// Ein Themenbereich ohne Zuordnung gilt als veranstaltungsübergreifend.
public class OrgaAreaEvent
{
    public Guid AreaId { get; set; }
    public OrgaArea Area { get; set; } = null!;
    public Guid EventId { get; set; }
}

// Ein Eintrag in einem Themenbereich. Type: "link" | "gdrive" | "website" | "planner" | "file" |
// "image" | "text" | "drawio". Je nach Typ ist Url, PlannerBoardId, die Datei (StoredName …),
// TextHtml oder DiagramXml gesetzt. Bei "drawio" ist die Datei das PNG-Vorschaubild (mit
// eingebettetem Diagramm, von draw.io exportiert).
public class OrgaItem
{
    public Guid Id { get; set; }
    public Guid AreaId { get; set; }
    public OrgaArea Area { get; set; } = null!;
    public string Type { get; set; } = "link";
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Url { get; set; }
    public Guid? PlannerBoardId { get; set; }
    // Datei in der internen Orga-Ablage (Upload-Volume, Unterordner "_orga", nie öffentlich).
    public string? FileName { get; set; }
    public string? StoredName { get; set; }
    public string? ContentType { get; set; }
    public long? FileSizeBytes { get; set; }
    public string? TextHtml { get; set; }
    // draw.io-Diagramm (mxfile-XML), nur bei Type "drawio"
    public string? DiagramXml { get; set; }
    public int SortOrder { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Wann ein Nutzer ein Item zuletzt geöffnet hat — die Widgets zeigen pro Person die zuletzt
// benutzten Items ihres Themenbereichs.
public class OrgaItemUsage
{
    public Guid UserId { get; set; }
    public Guid ItemId { get; set; }
    public OrgaItem Item { get; set; } = null!;
    public DateTime LastUsedAt { get; set; } = DateTime.UtcNow;
}

// Persönliche Dashboard-Einstellungen (Darstellung je Widget: Liste/Kacheln, Reihenfolge,
// ausgeblendete Widgets, Event-Filter) als JSON — Aufbau bestimmt allein das Frontend.
public class OrgaUserPrefs
{
    public Guid UserId { get; set; }
    public string PrefsJson { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ── Orga-Finanzen (Themenbereich der Art "finance") ─────────────────────────

// Budget-Kategorie eines Finanz-Themenbereichs, z.B. "Requisiten" (Ausgabe, Plan 500 €) oder
// "Spenden" (Einnahme). Kind: "expense" | "income".
public class OrgaFinanceCategory
{
    public Guid Id { get; set; }
    public Guid AreaId { get; set; }
    public OrgaArea Area { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = "expense";
    public decimal? PlannedAmount { get; set; }
    public int SortOrder { get; set; }
}

// Eine Buchung (Ausgabe oder sonstige Einnahme). Einnahmen aus Anmeldungen werden NICHT gebucht,
// sondern live aus den zugeordneten Veranstaltungen gerechnet (siehe OrgaFinanceService).
// Amount ist immer positiv, Kind bestimmt die Richtung.
public class OrgaFinanceEntry
{
    public Guid Id { get; set; }
    public Guid AreaId { get; set; }
    public OrgaArea Area { get; set; } = null!;
    public Guid? CategoryId { get; set; }
    public OrgaFinanceCategory? Category { get; set; }
    public string Kind { get; set; } = "expense";
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? Counterparty { get; set; }
    // Beleg in der internen Orga-Ablage
    public string? ReceiptFileName { get; set; }
    public string? ReceiptStoredName { get; set; }
    public string? ReceiptContentType { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ── Rollen-Ansicht (Themenbereich der Art "roles") ──────────────────────────

// Ein Charakter einer Rollengruppe ("Rollen: Scoia'tael") mit Darsteller-Kontakt.
// CharacterType: "pc" (Spielercharakter) | "npc" (NSC). Porträt in der internen Orga-Ablage.
public class OrgaCharacter
{
    public Guid Id { get; set; }
    public Guid AreaId { get; set; }
    public OrgaArea Area { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? Role { get; set; }
    public string CharacterType { get; set; } = "npc";
    public string? SummaryHtml { get; set; }
    public string? PortraitStoredName { get; set; }
    public string? PortraitContentType { get; set; }
    // Darsteller (Kopie der Kontaktdaten; optional mit einer Anmeldung verknüpft)
    public string? PlayerName { get; set; }
    public string? PlayerEmail { get; set; }
    public string? PlayerPhone { get; set; }
    public string? PlayerNotes { get; set; }
    public Guid? RegistrationId { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Verstrickung zwischen zwei Charakteren — auch über Rollengruppen hinweg.
// Kind: "ally" | "enemy" | "family" | "love" | "business" | "other". Mutual = gilt in beide Richtungen.
public class OrgaRelation
{
    public Guid Id { get; set; }
    public Guid FromCharacterId { get; set; }
    public OrgaCharacter From { get; set; } = null!;
    public Guid ToCharacterId { get; set; }
    public OrgaCharacter To { get; set; } = null!;
    public string Label { get; set; } = string.Empty;
    public string Kind { get; set; } = "other";
    public bool Mutual { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
