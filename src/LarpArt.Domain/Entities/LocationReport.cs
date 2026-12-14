namespace LarpArt.Domain.Entities;

/// <summary>
/// Bericht einer Orga über eine Location, meist nach einer Veranstaltung: Erfahrungen, Idealbelegung, Bewertungen, Kommunikation
/// mit dem Haus, zusätzliche Optionen und Umgebung. Zeigt auf genau eine Location und lässt sich nach Location, Autor und Datum
/// (Aufenthalt) aufschlüsseln. Nur intern für die Orga, geht nie an Location-Hubs.
/// </summary>
public class LocationReport
{
    public Guid Id { get; set; }
    public Guid LocationId { get; set; }
    public Location Location { get; set; } = null!;
    /// <summary>Konto des Autors; der Name wird beim Lesen aufgelöst (gelöschtes Konto = kein Name mehr).</summary>
    public Guid AuthorUserId { get; set; }
    /// <summary>Veranstaltung, auf die sich der Bericht bezieht (freiwillig).</summary>
    public Guid? EventId { get; set; }
    public Event? Event { get; set; }

    /// <summary>Datum des Aufenthalts bzw. der Besichtigung (Beginn), Grundlage der Aufschlüsselung nach Datum.</summary>
    public DateOnly VisitFrom { get; set; }
    public DateOnly? VisitTo { get; set; }

    public string Title { get; set; } = string.Empty;
    /// <summary>Der eigentliche Bericht.</summary>
    public string? Text { get; set; }

    /// <summary>Tatsächliche Belegung (Personen insgesamt).</summary>
    public int? Attendance { get; set; }
    /// <summary>Idealbelegung: von–bis Personen, dazu eine Begründung (z. B. „ab 60 wird die Küche eng“).</summary>
    public int? IdealMin { get; set; }
    public int? IdealMax { get; set; }
    public string? IdealNotes { get; set; }

    /// <summary>Bewertungen 1–5 (leer = nicht bewertet).</summary>
    public int? RatingOverall { get; set; }
    public int? RatingCommunication { get; set; }
    public int? RatingAccommodation { get; set; }
    public int? RatingGrounds { get; set; }
    public int? RatingCatering { get; set; }
    public int? RatingValue { get; set; }
    /// <summary>Würden wir wieder buchen? (leer = keine Angabe)</summary>
    public bool? WouldBookAgain { get; set; }

    /// <summary>Kommunikation mit dem Haus: Ansprechpartner, Erreichbarkeit, Absprachen, Abrechnung.</summary>
    public string? CommunicationNotes { get; set; }
    /// <summary>Umgebung: Nachbarn, Lärm, Einkauf, Bahnhof, Krankenhaus, Spielgelände außerhalb.</summary>
    public string? Surroundings { get; set; }
    public string? Pros { get; set; }
    public string? Cons { get; set; }
    /// <summary>Tipps für die nächste Orga.</summary>
    public string? Tips { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Zusätzliche Optionen des Hauses (Brennholz, Verpflegung, Bettwäsche …), mit Preis und ob genutzt.</summary>
    public ICollection<LocationReportOption> Options { get; set; } = [];
}

public class LocationReportOption
{
    public Guid Id { get; set; }
    public Guid ReportId { get; set; }
    public LocationReport Report { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    /// <summary>Preis als Text, z. B. „5 € pro Person und Nacht“.</summary>
    public string? Price { get; set; }
    public string? Notes { get; set; }
    /// <summary>Haben wir genutzt.</summary>
    public bool Booked { get; set; }
    public int SortOrder { get; set; }
}
