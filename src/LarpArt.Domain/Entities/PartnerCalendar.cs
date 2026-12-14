namespace LarpArt.Domain.Entities;

/// <summary>
/// Partner-Kalender (z.B. der Kalender der Hexer-Charta), an den diese Instanz ihre Termine meldet. Mehrere möglich. Gemeldet werden
/// veröffentlichte, nicht geheime Events mit dem Haken „Im Partner-Kalender zeigen“, immer als vollständige Liste: Was hier nicht
/// mehr dabei ist, entfernt der Partner. Zugang per Schlüssel, den der Admin des Partners für die Domain dieser Instanz vergibt.
/// </summary>
public class PartnerCalendar
{
    public const string ApiKeyProtectorPurpose = "LarpArt.PartnerCalendar.ApiKey.v1";

    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>https-Adresse des Partners ohne Pfad, z.B. https://hexer-charta.de</summary>
    public string BaseUrl { get; set; } = string.Empty;
    /// <summary>Aus = Termine beim Partner einmal zurückziehen, danach nichts mehr senden.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Schlüssel des Partners, per Data Protection verschlüsselt (null = keiner).</summary>
    public string? ApiKeyProtected { get; set; }
    /// <summary><see cref="PartnerCalendarStatus"/></summary>
    public string Status { get; set; } = PartnerCalendarStatus.New;
    public string? LastError { get; set; }
    /// <summary>Vom Partner abgelehnte Termine des letzten Abgleichs (JSON-Liste: externalId, error).</summary>
    public string? ItemErrorsJson { get; set; }
    /// <summary>SHA-256 der zuletzt erfolgreich gemeldeten Liste: unverändert = nicht erneut senden (außer beim stündlichen Abgleich).</summary>
    public string? LastPayloadHash { get; set; }
    /// <summary>Anzahl der zuletzt gemeldeten Termine.</summary>
    public int LastCount { get; set; }
    public DateTime? LastPushAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    /// <summary>Nach einem Fehler erst ab diesem Zeitpunkt erneut versuchen.</summary>
    public DateTime? NextAttemptAt { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class PartnerCalendarStatus
{
    /// <summary>Kein Schlüssel oder noch nicht gemeldet.</summary>
    public const string New = "new";
    public const string Active = "active";
    /// <summary>Schlüssel falsch oder die Domain ist beim Partner nicht (mehr) freigeschaltet.</summary>
    public const string Rejected = "rejected";
    /// <summary>Partner nicht erreichbar oder unerwartete Antwort; wird später erneut versucht.</summary>
    public const string Error = "error";
}
