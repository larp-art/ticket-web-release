namespace LarpArt.Domain.Entities;

// Check-In-App (API v2, CheckInV2Controller): Geräte arbeiten offline auf einem Snapshot der
// Veranstaltung und schicken ihre Aktionen später als Operationen. Der Server wendet sie an,
// hält Konflikte zurück und protokolliert alles.

// Ein für eine Veranstaltung eingerichtetes Gerät (Laptop, Tablet). Der Snapshot gehört zum Gerät,
// nicht zur Person — mehrere Helfer melden sich nacheinander darauf an (CheckInDeviceSession).
public class CheckInDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public string Name { get; set; } = string.Empty;
    // SHA-256 des Geräte-Geheimnisses (Hex); das Geheimnis selbst kennt nur das Gerät
    public string SecretHash { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSeenAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

// Anmeldung einer Person auf einem Gerät. Offline durchgeführte Operationen dieser Person werden
// angenommen, wenn ihr Zeitpunkt in eine Sitzung fällt — auch wenn später jemand anderes hochlädt.
public class CheckInDeviceSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeviceId { get; set; }
    public Guid UserId { get; set; }
    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    // Zufallsschlüssel (Base64) für die HMAC-Signatur der Aktionen dieser Sitzung — die App speichert ihn nur PIN-verschlüsselt
    public string SigningKey { get; set; } = string.Empty;
}

// Änderungsprotokoll der Anmeldungen, geschrieben per Datenbank-Trigger (siehe Migration
// CheckInSync) — erfasst damit jede Änderung, egal aus welchem Teil des Systems. TxId ist die
// Transaktionsnummer (pg_current_xact_id); der Cursor der App ist ein Snapshot-xmin, darüber
// gehen auch Änderungen langsamer, später bestätigter Transaktionen nicht verloren.
public class CheckInChange
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public Guid RegistrationId { get; set; }
    public long TxId { get; set; }
    public DateTime ChangedAt { get; set; }
}

// Jede von einem Gerät hochgeladene Operation mit Ergebnis. Die Id vergibt die App — eine
// wiederholt gesendete Operation (Verbindungsabbruch) bekommt das gespeicherte Ergebnis zurück.
// Einchecken, Auschecken und Zurücknehmen in der Web-Ansicht stehen mit DeviceId = WebDeviceId im selben Protokoll.
public class CheckInOperation
{
    public static readonly Guid WebDeviceId = Guid.Empty;

    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Guid? RegistrationId { get; set; }
    public Guid DeviceId { get; set; }
    // Wer die Aktion ausgeführt hat (signiert mit ihrem Sitzungsschlüssel) …
    public Guid UserId { get; set; }
    // … und wessen Anmeldung sie hochgeladen hat (kann offline eine andere Person am selben Gerät sein)
    public Guid? UploadedByUserId { get; set; }
    public string Type { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public bool Offline { get; set; }
    public DateTime ClientTime { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
    // Applied | Duplicate | Conflict | Rejected
    public string Result { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Message { get; set; }
}

// Zurückgehaltene Offline-Operation, die nicht automatisch angewendet werden konnte. Lösen darf,
// wer "Check-In-Konflikte lösen" hat (RoleConfig.CanResolveCheckInConflicts).
public class CheckInConflict
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public Guid? RegistrationId { get; set; }
    public Guid OperationId { get; set; }
    // z.B. DoubleCheckIn, NotPaid, TicketInvalid, FieldChanged, AmountMismatch, AlreadyPaid, CapacityExceeded
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    // Stand der Anmeldung auf dem Server, als der Konflikt entstand (JSON)
    public string? ServerStateJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // Open | Applied | Discarded
    public string Status { get; set; } = "Open";
    public Guid? ResolvedByUserId { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public string? ResolutionNote { get; set; }
}
