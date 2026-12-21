namespace LarpArt.Domain.Entities;

/// <summary>
/// Zwischenstand der Nutzungszähler einer Stunde (Telemetrie, siehe LarpArt.Api.Telemetry). Der Zähler im Speicher schreibt
/// jede Minute hierher, damit ein Neustart nichts verliert. Ist die Stunde zu einem Paket geschnürt, werden die Zeilen gelöscht.
/// Nur Zahlen, nie Bezug zu Personen: Key ist ein fester Name wie "anmeldung" oder "addon:Shop".
/// </summary>
public class TelemetryCounter
{
    public long Id { get; set; }
    public DateTime HourStartUtc { get; set; }
    public string Key { get; set; } = "";
    public long Count { get; set; }

    /// <summary>Nur bei Dauern (Key beginnt mit "dauer."): Summe, kürzeste und längste Dauer in Sekunden.</summary>
    public double? SumSeconds { get; set; }
    public double? MinSeconds { get; set; }
    public double? MaxSeconds { get; set; }
}

/// <summary>
/// Ein Telemetrie-Paket, genau so, wie es an larp-art.eu geht (PayloadJson). Normal eines je Stunde; „Jetzt senden“ schließt
/// den laufenden Abschnitt vorzeitig ab, dann teilen sich mehrere Pakete eine Stunde (PeriodStartUtc bis PeriodEndUtc, nie
/// über eine Stundengrenze). Bleibt als Log stehen, damit Admins unter Einstellungen → Telemetrie sehen, was gesendet wurde
/// oder noch wartet.
/// </summary>
public class TelemetryPackage
{
    public long Id { get; set; }

    /// <summary>Stunde, zu der der Zeitraum gehört (volle Stunde, UTC).</summary>
    public DateTime HourStartUtc { get; set; }
    public DateTime PeriodStartUtc { get; set; }
    public DateTime PeriodEndUtc { get; set; }
    public DateTime CreatedAt { get; set; }
    public string PayloadJson { get; set; } = "{}";

    /// <summary>pending = wartet (noch nicht oder erfolglos versucht), sent = von larp-art.eu angenommen, expired = zu alt zum Nachliefern.</summary>
    public string Status { get; set; } = TelemetryPackageStatus.Pending;
    public int Attempts { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }
}

public static class TelemetryPackageStatus
{
    public const string Pending = "pending";
    public const string Sent = "sent";
    /// <summary>Zu alt zum Nachliefern (älter als 30 Tage), bleibt nur im Log.</summary>
    public const string Expired = "expired";
}
