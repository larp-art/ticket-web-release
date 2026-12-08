namespace LarpArt.Domain.Entities;

/// <summary>
/// Ein Exchange Hub (z.B. larp-locations.eu), an den diese Instanz ihre Locations liefert. Mehrere möglich; der Standard-Hub
/// wird beim ersten Start angelegt. Zugang per API-Schlüssel: Der Hub-Admin vergibt ihn, ein Admin der Instanz hinterlegt ihn.
/// </summary>
public class LocationHub
{
    public const string ApiKeyProtectorPurpose = "LarpArt.LocationHub.ApiKey.v1";

    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>https-Adresse des Hubs ohne Pfad, z.B. https://larp-locations.eu</summary>
    public string BaseUrl { get; set; } = string.Empty;
    /// <summary>Aus = keine Lieferungen, keine Abfragen.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Änderungen an Locations automatisch liefern (sonst nur von Hand).</summary>
    public bool AutoPush { get; set; } = true;
    /// <summary>Vom Admin hinterlegter API-Schlüssel des Hubs, per Data Protection verschlüsselt (null = keiner, ggf. Standardschlüssel).</summary>
    public string? ApiKeyProtected { get; set; }
    /// <summary><see cref="LocationHubStatus"/></summary>
    public string Status { get; set; } = LocationHubStatus.New;
    public string? LastError { get; set; }
    public DateTime? LastContactAt { get; set; }
    public DateTime? LastCheckAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<LocationHubLink> Links { get; set; } = [];
}

public static class LocationHubStatus
{
    /// <summary>Kein Schlüssel oder noch nicht geprüft.</summary>
    public const string New = "new";
    /// <summary>Schlüssel gültig, die Anwendung wartet beim Hub noch auf Freigabe.</summary>
    public const string Pending = "pending";
    public const string Active = "active";
    /// <summary>Schlüssel unbekannt oder gesperrt.</summary>
    public const string Rejected = "rejected";
}

/// <summary>Stand einer Location auf einem Hub: was zuletzt geliefert wurde und ob seitdem etwas geändert ist.</summary>
public class LocationHubLink
{
    public Guid Id { get; set; }
    /// <summary>Ohne Fremdschlüssel: Nach dem Löschen einer Location bleibt die Verknüpfung, bis der Hub sie zurückgezogen hat.</summary>
    public Guid LocationId { get; set; }
    public Guid HubId { get; set; }
    public LocationHub Hub { get; set; } = null!;

    /// <summary>Muss (erneut) geliefert werden.</summary>
    public bool Dirty { get; set; }
    /// <summary>Beim nächsten Lauf beim Hub zurückziehen (Location gelöscht oder Lieferung abgeschaltet).</summary>
    public bool Withdraw { get; set; }
    public DateTime? ChangedAt { get; set; }
    public DateTime? PushedAt { get; set; }
    /// <summary>SHA-256 der zuletzt gelieferten Daten: unverändert = nicht erneut liefern.</summary>
    public string? PayloadHash { get; set; }
    public Guid? HubRecordId { get; set; }
    public int? HubVersion { get; set; }
    public string? HubUri { get; set; }
    /// <summary>Status beim Hub: active, merged, hidden, deleted.</summary>
    public string? HubStatus { get; set; }
    public string? LastError { get; set; }
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }

    /// <summary>Beim Zurückziehen nicht löschen, sondern an den Hub übergeben: Die Location wurde hier gelöscht, der Eintrag beim
    /// Hub bleibt und gehört danach dem Hub.</summary>
    public bool Release { get; set; }
    /// <summary>Erweiterte Fassungen dieser Location beim Hub (JSON-Liste: id, version, updatedAt, source, author), Stand der
    /// letzten Abfrage. Andere haben dort eine Kopie angelegt und ergänzt.</summary>
    public string? VariantsJson { get; set; }
    /// <summary>Je Fassung (Kennung) die Version, die die Orga hier schon gesehen hat: übernommen, als Kopie geladen oder
    /// ausgeblendet. Eine neuere Version meldet sich wieder.</summary>
    public string? VariantsHandledJson { get; set; }
    public DateTime? VariantsCheckedAt { get; set; }

    /// <summary>Nur aus der letzten Abfrage beim Hub, nicht gespeichert: Die eigene Version ist dort einer anderen Version
    /// untergeordnet (historisiert). null = nicht untergeordnet oder gerade nicht abgefragt.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public Guid? OwnHistorizedInto { get; set; }
    /// <summary>Nur aus der letzten Abfrage beim Hub: Die eigene Version ist dort die aktuelle (zuletzt geänderte, nicht historisierte).
    /// null = gerade nicht abgefragt oder Hub vor 0.7.0.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool? OwnIsCurrent { get; set; }
}
