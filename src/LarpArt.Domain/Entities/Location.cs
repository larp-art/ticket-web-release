using LarpArt.Domain.Enums;

namespace LarpArt.Domain.Entities;

public class Location
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Description { get; set; }
    public LocationType Types { get; set; } = LocationType.None;
    public int? MaxCapacity { get; set; }
    public string? GoogleMapsUrl { get; set; }
    /// <summary>Koordinaten (WGS 84); fehlen sie, liest die Instanz sie aus dem Google-Maps-Link.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    /// <summary>what3words-Adresse (drei Wörter ohne „///“, z. B. gelb.haus.baum): Eingang, Parkplatz oder Treffpunkt auf 3 m genau.</summary>
    public string? What3Words { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Letzte Änderung an der Location oder ihren Links, Dokumenten, Arealen und Räumen (LDX: updatedAt).</summary>
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Nicht an Location-Hubs pushen (Standard: pushen). Von einem Hub gezogene Locations werden nie gepusht.</summary>
    public bool HubPushDisabled { get; set; }
    /// <summary>Inaktiv: wird in der Liste standardmäßig ausgeblendet und im Event-Editor nicht mehr angeboten. Daten, Berichte,
    /// Events und Hub-Abgleich bleiben unverändert.</summary>
    public bool Inactive { get; set; }
    /// <summary>Konto, das die Location angelegt (oder von einem Hub gezogen) hat. Nur dieses Konto und Admins dürfen sie
    /// inaktiv setzen. Bei Locations von vor dieser Spalte leer: dann nur Admins.</summary>
    public Guid? CreatedByUserId { get; set; }

    // Von einem Location-Hub gezogen (übernommen): Herkunft und Stand beim letzten Ziehen. Strukturelle Änderungen meldet die Orga
    // beim Hub (Infofeld dort), nicht per Push.
    public Guid? PulledFromHubId { get; set; }
    public Guid? PulledRecordId { get; set; }
    public string? PulledRecordUri { get; set; }
    public long? PulledRevision { get; set; }
    public DateTime? PulledAt { get; set; }
    /// <summary>Werte je Feld beim letzten Ziehen, vom Hub und wie danach hier gespeichert (siehe LocationHubPull): Grundlage,
    /// um beim erneuten Ziehen Änderungen auf beiden Seiten zu erkennen.</summary>
    public string? PulledSnapshotJson { get; set; }
    /// <summary>Stand des Datensatzes beim Hub, der hier noch nicht geladen ist (Felder zu übernehmen oder zu entscheiden); null =
    /// nichts Neues. Der Hintergrundlauf prüft stündlich (LocationHubPull.RefreshPulledAsync).</summary>
    public long? HubUpdateRevision { get; set; }
    /// <summary>Von der Orga übersprungener Stand: Erst ein neuerer gilt wieder als Neuerung.</summary>
    public long? HubSkippedRevision { get; set; }
    /// <summary>Letzte Prüfung auf Neuerungen beim Hub.</summary>
    public DateTime? HubCheckedAt { get; set; }

    /// <summary>Von einem Hub übernommen (nicht gespeichert).</summary>
    public bool IsPulled => PulledRecordId != null;

    public ICollection<Event> Events { get; set; } = [];
    public ICollection<LocationDocument> Documents { get; set; } = [];
    public ICollection<LocationLink> Links { get; set; } = [];
    public ICollection<LocationArea> Areas { get; set; } = [];
}
