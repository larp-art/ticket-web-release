using LarpArt.Localization;

namespace LarpArt.Domain.Entities;

public class Registration
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    // Pflichtfelder
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public DateTime BirthDate { get; set; }
    public Guid ParticipantCategoryId { get; set; }
    public bool AgbAccepted { get; set; }

    /// <summary>Sprache der Anmeldung (Sprache der Oberfläche beim Anmelden): In ihr gehen die Nachrichten an die Person. null = Standardsprache.</summary>
    public string? Language { get; set; }

    // Optionale Felder
    public string? ImportantInfo { get; set; }
    /// <summary>Einwilligung in die Verarbeitung der Gesundheitsangaben in <see cref="ImportantInfo"/>: wann sie bei der Anmeldung
    /// angekreuzt wurde und mit welchem Wortlaut (in der Sprache der Anmeldung). null = keine erfasst (Einwilligung nicht
    /// eingeschaltet, Feld leer oder von der Orga eingetragen).</summary>
    public DateTime? HealthConsentAt { get; set; }
    public string? HealthConsentText { get; set; }
    public string? AdditionalBookingIdsJson { get; set; }
    public string? CharacterName { get; set; }
    public string? CharacterGroup { get; set; }
    public string? CharacterDescription { get; set; }
    public string? CharacterType { get; set; }
    public string? CharacterImageUrl { get; set; }
    /// <summary>Charakterdaten im Ticket anpassen: null = wie die Veranstaltung, sonst freigeschaltet oder gesperrt (siehe CharacterEditing).</summary>
    public bool? CharacterEditOverride { get; set; }
    /// <summary>Letzte Änderung der Charakterdaten durch die teilnehmende Person, bis die Orga sie als gesehen abhakt (Markierung in der
    /// Ticketverwaltung). Der Verlauf steht in <see cref="RegistrationCharacterChange"/>.</summary>
    public DateTime? CharacterChangedAt { get; set; }

    public string? AssignedGroup { get; set; }
    /// <summary>Von Hand gesetzte Lagergruppe, hat Vorrang vor der aus <see cref="AssignedGroup"/>. null = nach der Gruppe.</summary>
    public Guid? CampGroupId { get; set; }
    public string? AssignedRoom { get; set; }
    public decimal? PaidAmount { get; set; }
    // Beim Bezahlen an der Tür in PaidAmount enthaltener Barzahlerzuschlag bzw. Kaution. Beides ist kein
    // Guthaben auf den Ticketpreis (siehe PaidTowardsPrice); die Kaution gibt es beim Auschecken zurück.
    public decimal? PaidSurcharge { get; set; }
    public decimal? PaidDeposit { get; set; }

    /// <summary>Was vom Bezahlten auf Ticket und Zusatzbuchungen anzurechnen ist (ohne Zuschlag und Kaution) —
    /// Grundlage für den Restbetrag in Zahlungsaufforderungen.</summary>
    public decimal? PaidTowardsPrice => PaidAmount is { } paid ? paid - (PaidSurcharge ?? 0) - (PaidDeposit ?? 0) : null;
    // Summe der Rabatte dieser Anmeldung (Einzelheiten in Discounts) — Bezeichnungen mit Komma verbunden, Beträge addiert.
    // Hält RegistrationPricing.SyncDiscountTotal aktuell; Mails, Zahlungsaufforderungen und Finanzen rechnen damit. null = kein Rabatt.
    public string? DiscountLabel { get; set; }
    public decimal? DiscountAmount { get; set; }
    public ICollection<RegistrationDiscount> Discounts { get; set; } = [];
    // Von der Orga angewendeter Spätzahlerzuschlag, null = keiner. Festgeschrieben, spätere Änderungen am Event ändern ihn nicht.
    public decimal? LateFeeAmount { get; set; }
    public DateTime? LateFeeAppliedAt { get; set; }
    // Wegen ausstehender Zahlung für ungültig erklärt: Status ist Cancelled, der Grund bleibt intern.
    // Wird beim nächsten Statuswechsel gelöscht.
    public DateTime? InvalidatedAt { get; set; }
    public string? InvalidReason { get; set; }
    // Ab hier zählt das Zahlungsziel: erster Wechsel auf Bestätigt, Teilzahlung oder Bezahlt, oder die erste von Hand
    // verschickte Zahlungsaufforderung. null = noch nicht zur Zahlung aufgefordert, also keine Frist, kein Verzug und kein
    // Spätzahlerzuschlag. Einmal gesetzt bleibt der Zeitpunkt, auch bei weiteren Aufforderungen.
    public DateTime? PaymentPeriodStartedAt { get; set; }
    // Erste Bestätigung (Bestätigt, Teilzahlung oder Bezahlt) und erste vollständige Zahlung (Bezahlt) — Beginn der
    // Zeitpunkt der Bestätigung bzw. vollständigen Zahlung (Anzeige in der Ticketverwaltung). Bei Altdaten null.
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? PaidAt { get; set; }
    // Storno: wann, ob von den Teilnehmenden selbst ("Meine Buchung"), ob in der Stufe "kostenfrei" der Storno-Staffel
    // (volle Rückzahlung; Spaltenname aus der früheren Widerrufsfrist) und die Stornogebühr der Stufe "gegen Gebühr".
    // Wird bei jedem Wechsel aus "Storniert" heraus gelöscht.
    public DateTime? CancelledAt { get; set; }
    public bool CancelledBySelf { get; set; }
    public bool CancelledAsWithdrawal { get; set; }
    public decimal? CancellationFee { get; set; }
    // Selbst stornierte Zusatzbuchungen ("Meine Buchung") nach der kostenfreien Stufe: was davon fällig bleibt (Gebühr der
    // Stufe "gegen Gebühr" bzw. ab "nur Übertragung" der volle Preis, also keine Erstattung). Summe über alle stornierten
    // Zusatzbuchungen, eigene Preiszeile (RegistrationPricing.AppendAddonCancellationFee). null = nichts.
    public decimal? AddonCancellationFee { get; set; }
    // Preisstufen (Event.PaymentPolicy "Stages"): Ticketpreis, der mit der vollständigen Zahlung innerhalb einer Stufe
    // festgeschrieben wurde, dazu Eingangstag, Stufe und ihre Bezeichnung zum Anzeigen. null = noch nicht festgeschrieben,
    // dann gilt der Preis der heute laufenden Stufe (siehe PriceStages, PaymentStageLock).
    public decimal? StagePriceLocked { get; set; }
    public DateOnly? StageLockedOn { get; set; }
    public Guid? StageLockedId { get; set; }
    public string? StageLockedLabel { get; set; }
    // Ticketübertragung (Stufe "nur Übertragung" der Storno-Staffel): Die bisherige Person fragt sie für Name/E-Mail der
    // Ersatzperson an; die bekommt einen einmaligen Link (nur der Hash steht hier) zum Anmeldeformular im Übernahme-Modus.
    // Das Ticket bleibt bis zur Übernahme gültig. Danach verweisen altes und neues Ticket aufeinander.
    public string? TransferTokenHash { get; set; }
    public DateTime? TransferRequestedAt { get; set; }
    public string? TransferRequestName { get; set; }
    public string? TransferRequestEmail { get; set; }
    public Guid? TransferredFromId { get; set; }
    public Guid? TransferredToId { get; set; }
    // Nur für die Telemetrie und nur beim Anlegen: Neuanmeldung aus dem Web-Check-in, zählt als "an der Tür". Steht nicht
    // in der Datenbank.
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool CreatedAtDoor { get; set; }

    public void ClearTransferRequest()
    {
        TransferTokenHash = null;
        TransferRequestedAt = null;
        TransferRequestName = null;
        TransferRequestEmail = null;
    }
    // Rechnung (PDF entsteht im Browser): Nummer und Datum werden beim ersten Erzeugen vergeben und bleiben danach gleich.
    // null = noch keine Rechnung erstellt. Eindeutig (Unique-Index), siehe InvoiceService.
    public string? InvoiceNumber { get; set; }
    public DateTime? InvoiceDate { get; set; }

    public string Status { get; set; } = "Pending";
    public string CryptCode { get; set; } = string.Empty;
    // Ticketkennung für QR-Code/Strichcode am Check-In (siehe TicketCode) — eigener Zufallswert,
    // nicht die Id und nicht der CryptCode; "Neu ausstellen" im Admin ersetzt ihn.
    public Guid CheckInToken { get; set; } = Guid.NewGuid();
    public string? TransferNote { get; set; }
    public int? TicketNumber { get; set; }
    public bool CheckedIn { get; set; }
    public DateTime? CheckedInAt { get; set; }
    // Abreise (Check-In-App "Auschecken"): der Check-in bleibt erhalten, erneutes Einchecken (Wiederkehr) setzt das zurück
    public bool CheckedOut { get; set; }
    public DateTime? CheckedOutAt { get; set; }
    // Kaution beim Auschecken: null = noch nicht abgerechnet, sonst der zurückgegebene Betrag
    // (einbehalten = PaidDeposit − DepositReturned, Grund in DepositNote)
    public decimal? DepositReturned { get; set; }
    public string? DepositNote { get; set; }
    public string? CustomFieldAnswersJson { get; set; }
    // Antwort auf die kategoriespezifische Zusatzfrage (siehe EventParticipantCategory.InfoPrompt),
    // z.B. die konkreten Zeltmaße, wenn die gewählte Kategorie das abfragt.
    public string? CategoryInfo { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Wann zuletzt eine Bewerbung angefordert wurde (automatisch bei bewerbungspflichtigem
    /// Charaktertyp oder manuell per "Bewerbung anfordern") — Basis für die "Aufforderungen"-Statistik.</summary>
    public DateTime? ApplicationRequestedAt { get; set; }

    private static readonly HashSet<string> ValidStatuses =
        ["Pending", "Confirmed", "Waitlisted", "Paid", "PartialPayment", "Cancelled", "Transferred"];

    public void UpdateStatus(string status, string? transferNote = null)
    {
        if (!ValidStatuses.Contains(status))
            throw new ArgumentException(L.T("registrations.status.invalidValue", ("status", status)), nameof(status));
        var wasCancelled = Status == "Cancelled";
        Status = status;
        var now = DateTime.UtcNow;
        if (status is "Confirmed" or "PartialPayment" or "Paid")
        {
            StartPaymentPeriod();
            ConfirmedAt ??= now;
        }
        if (status == "Paid") PaidAt ??= now;
        if (status != "Cancelled" || !wasCancelled)
        {
            // Storno von der Orga (oder kein Storno mehr) — die Kennzeichen setzt nur der Selbst-Storno, siehe MarkSelfCancelled
            CancelledAt = status == "Cancelled" ? now : null;
            CancelledBySelf = false;
            CancelledAsWithdrawal = false;
            CancellationFee = null;
        }
        InvalidatedAt = null;
        InvalidReason = null;
        if (transferNote != null) TransferNote = transferNote;
    }

    public void StartPaymentPeriod() => PaymentPeriodStartedAt ??= DateTime.UtcNow;

    // Storno über "Meine Buchung": free = Stufe "kostenfrei", fee = Stornogebühr der Stufe "gegen Gebühr"
    public void MarkSelfCancelled(bool free, decimal? fee = null)
    {
        UpdateStatus("Cancelled");
        CancelledBySelf = true;
        CancelledAsWithdrawal = free;
        CancellationFee = free ? null : fee;
    }
}
