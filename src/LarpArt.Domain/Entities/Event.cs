namespace LarpArt.Domain.Entities;

public class Event
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? TitleEn { get; set; }
    public string? Subtitle { get; set; }
    public string? SubtitleEn { get; set; }

    // URL-freundlicher Name, z.B. "sommerlarp-2025" für /events/sommerlarp-2025
    public string Slug { get; set; } = string.Empty;

    public string? Description { get; set; }
    public string? DescriptionEn { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public bool HasTime { get; set; } = false;
    public bool IsPublished { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // Wer sie angelegt hat (bei älteren null). Dessen Freigabe als Eventadmin kann nur ein Admin ändern, siehe EventAccess.
    public Guid? CreatedByUserId { get; set; }

    public Guid? LocationId { get; set; }
    public Location? Location { get; set; }
    public string? LocationNotes { get; set; }
    public string? LocationNotesEn { get; set; }
    // Hinweis "Neuerungen von der Location" in der Spielerverteilung ausgeblendet (seit wann); einblenden nur bei der Location
    public DateTime? LocationNewsHiddenAt { get; set; }

    public int? TotalCapacity { get; set; }
    public bool ShowFreeSlots { get; set; } = false;
    // Blendet auf der Eventseite die Gesamtplatzzahl und die Spalte "Plätze" aus (unabhängig von ShowFreeSlots)
    public bool HideCapacity { get; set; } = false;
    // Zahlungsziel der Veranstaltung: "in x Tagen" (Days), feste Frist bis zu einem Datum (Date) oder beides
    // (Both) — Berechnung siehe PaymentDue.Compute. Ohne eigene Tage gilt die Zahl aus der Zahlungsvorlage.
    public string PaymentDeadlineMode { get; set; } = PaymentDeadlineModes.Days;
    public int? PaymentDeadlineDays { get; set; }
    public DateTime? PaymentDeadlineDate { get; set; }
    // Bei Zeitspanne + spätestem Zahlungseingang: den Zahlungseingang immer nennen. Sonst nur, wenn das Zahlungsziel später wäre.
    public bool PaymentDeadlineAlwaysShowDate { get; set; }
    // Spätzahlerzuschlag: ja oder nein, ein Betrag, und der Auslöser bestimmt, wann er fällig wird (siehe LateFees).
    // Die Orga wendet ihn von Hand an. Pro Ticketart: Betrag an EventParticipantCategory. Registration.LateFeeAmount hält
    // den angewendeten Betrag fest.
    public bool LateFeeEnabled { get; set; }
    // Zahlungskonzept: "Deadline" = Zahlungsziel (x Tage / fester Termin) plus Spätzahlerzuschlag (bisheriges Verhalten),
    // "Stages" = Preisstufen nach Zahlungseingang (Frühzahler, wird bis zum Event teurer). Bei "Stages" gelten Zahlungsziel und
    // Spätzahlerzuschlag dieser Veranstaltung nicht (ihre Daten bleiben gespeichert). Siehe LarpArt.Application.PriceStages.
    public string PaymentPolicy { get; set; } = PaymentPolicies.Deadline;
    // Preisstufen als JSON-Liste (PriceStage): Enddatum, Bezeichnung, Preis je Ticketart. Nach der letzten Stufe gilt der normale
    // Preis der Ticketart.
    public string? PriceStagesJson { get; set; }
    // Erinnerung vor dem Ende einer Preisstufe an bestätigte, noch nicht bezahlte Tickets: Off | EachStage | FirstStage,
    // StageReminderDays Tage vor dem Stufenende (E-Mail-Regel "PaymentStageReminder").
    public string StageReminderMode { get; set; } = StageReminderModes.Off;
    public int StageReminderDays { get; set; } = 7;
    public string LateFeeTrigger { get; set; } = "AfterDue";
    public bool LateFeePerCategory { get; set; }
    public decimal? LateFeeAmount { get; set; }
    public int MinAge { get; set; } = 18;
    // Optionales Titelbild: auf der Eventseite als Bühne (Hero) über die ganze Breite, Titel darauf. Wie Page.HeroImageUrl:
    // Mediathek-Pfad (/uploads/...) oder http(s)-Link; HeroImageOffsetY verschiebt den Ausschnitt (-300..300 px).
    public string? HeroImageUrl { get; set; }
    public int HeroImageOffsetY { get; set; }
    // Eigene Storno-Staffel dieser Veranstaltung (JSON wie SiteSettings.CancellationPolicyJson); null = die der Instanz
    public string? CancellationPolicyJson { get; set; }
    public string? TargetAudience { get; set; }
    public string? TargetAudienceEn { get; set; }
    public string? Accommodation { get; set; }
    public string? AccommodationEn { get; set; }
    public string? Catering { get; set; }
    public string? CateringEn { get; set; }
    public string? Tavern { get; set; }
    public string? TavernEn { get; set; }
    public string? Note { get; set; }
    public string? NoteEn { get; set; }
    public string? RegistrationInfo { get; set; }
    public string? RegistrationInfoEn { get; set; }
    public string? AgbUrl { get; set; }
    public string? AgbFileName { get; set; }
    // JSON array of selectable character type strings for this event's registration form
    public string? CharacterTypesJson { get; set; }
    // Wie viele Bewerbungen eine Anmeldung gleichzeitig offen haben darf („wenn nicht das, dann das“). Abgelehnte zählen
    // nicht mit, nach einer angenommenen Bewerbung kommt keine neue mehr dazu.
    public int MaxApplicationsPerRegistration { get; set; } = 5;

    public decimal? VatPercent { get; set; }
    public bool IsSecret { get; set; } = false;
    public bool IsInvitationOnly { get; set; } = false;
    /// <summary>
    /// Bewerbungsveranstaltung: Jede Anmeldung braucht eine Bewerbung (wie bei bewerbungspflichtigen Charaktertypen, aber
    /// unabhängig vom Typ). Eingegangene Anmeldungen belegen noch keinen Platz; erst die Zulassung einer Bewerbung bestätigt
    /// das Ticket. Regeln in <c>ApplicationEvents</c>.
    /// </summary>
    public bool IsApplicationEvent { get; set; } = false;
    /// <summary>An die Partner-Kalender melden (veröffentlicht und nicht geheim vorausgesetzt), siehe <see cref="PartnerCalendar"/>.</summary>
    public bool InPartnerCalendars { get; set; }
    /// <summary>Beim Partner als Charta-Termin kennzeichnen (nur mit <see cref="InPartnerCalendars"/>).</summary>
    public bool PartnerCalendarCharta { get; set; }

    public bool HasDeposit { get; set; }
    public decimal? UniformDepositAmount { get; set; }

    // Zahlungsempfänger für dieses eine Event — überschreibt SiteSettings.DefaultPaymentRecipientId,
    // wird selbst wieder von EventParticipantCategory.PaymentRecipientId überschrieben, falls
    // "perCategoryPaymentRecipients" für dieses Event aktiviert ist (siehe PaymentRecipientService).
    // Null = globaler Standard-Empfänger gilt unverändert.
    public Guid? PaymentRecipientId { get; set; }

    // Zahlungsarten: Überweisung (Kontodaten wie oben) und/oder PayPal-Link. Standard wie bisher: nur Überweisung.
    // PayPalRecipientId null = erster PayPal-Empfänger der Liste (siehe PayPalRecipients.ResolveAsync).
    public bool AllowBankTransfer { get; set; } = true;
    public bool AllowPayPal { get; set; }
    public Guid? PayPalRecipientId { get; set; }
    // Zusätzlich: offenen Betrag online über Stripe bezahlen (Knopf in "Meine Buchung"). Wirkt nur, wenn Stripe in den
    // Einstellungen eingerichtet und eingeschaltet ist (SiteSettings.StripeEnabled).
    public bool AllowStripe { get; set; }

    // Neues, explizites Gate für Fähigkeiten, die für die Rolle "CheckIn" bisher über feste
    // [Authorize(Roles=...)]-Listen unbedingt erlaubt waren — Default true, damit bestehende
    // Veranstaltungen durch die Migration nicht stillschweigend eingeschränkt werden.
    public bool CheckInCanCreateTickets { get; set; } = true;
    public bool CheckInCanEditTickets { get; set; } = true;

    // Wegweiser (Kachel "Check-In"): Karte der Spielerverteilung mit dem Platz der Person, getrennt für den Check-In der
    // Webseite und die Check-In-App (Services/CheckInWayfinding)
    public bool CheckInMapWeb { get; set; }
    public bool CheckInMapApp { get; set; }

    // Ticketkennung (Kachel "Check-In"): was steht auf dem Ticket — nur Ticketnummer, QR-Code,
    // Strichcode oder beides (TicketCode.Format*). Die Ticketnummer steht immer dabei.
    public string TicketCodeFormat { get; set; } = TicketCode.FormatNumber;
    // true = der Code geht zusätzlich mit der Mail "Zahlung eingegangen" raus, sonst nur unter "Meine Buchung"
    public bool TicketCodeInEmail { get; set; }

    // Teilnehmende dürfen ihre Charakterdaten im Ticket anpassen, auf Wunsch bis einschließlich CharacterEditUntil (Berlin).
    // Einzelne Tickets können abweichen (Registration.CharacterEditOverride), Regeln siehe CharacterEditing.
    public bool CharacterEditEnabled { get; set; }
    public DateOnly? CharacterEditUntil { get; set; }

    // Reihenfolge der Abschnitte auf der Veranstaltungsseite, Inhaltsbereiche stehen als "content:<Id>" darin
    public string? PageSectionsJson { get; set; }
    public string? FormSectionsJson { get; set; }
    // JSON-Liste der Felder, die im Anmeldeformular Pflicht sind (siehe RegistrationFormRules); null = Standard
    public string? RequiredFormFieldsJson { get; set; }

    // JSON-Objekt (key -> an/aus) der abschaltbaren Bereiche (Zielgruppe, Mindestalter, Zielkonten, Zahlungsziel, Rabatte,
    // Storno, MwSt, Check-In, Unterkunft, Zusatzbuchungen, Charaktertypen, Verpflegung/Taverne, Hinweise, Inhaltsbereiche …),
    // gewählt oben im Veranstaltungs-Editor. Ein abgeschalteter Bereich ist auch für Anmeldung, Seite und Mails aus, seine
    // Daten bleiben. Schlüssel und Regeln siehe EventModules.
    public string? ModuleConfigJson { get; set; }

    public ICollection<EventContent> Contents { get; set; } = [];
    public ICollection<EventInvitation> Invitations { get; set; } = [];
    public ICollection<RegistrationField> RegistrationFields { get; set; } = [];
    public ICollection<TicketType> TicketTypes { get; set; } = [];
    public ICollection<EventParticipantCategory> ParticipantCategories { get; set; } = [];
    public ICollection<EventAdditionalBooking> AdditionalBookings { get; set; } = [];
    // Rabattoptionen, die Teilnehmende bei der Anmeldung ankreuzen (siehe EventDiscountOption, RegistrationPricing)
    public ICollection<EventDiscountOption> DiscountOptions { get; set; } = [];
}

public static class PaymentPolicies
{
    public const string Deadline = "Deadline";
    public const string Stages = "Stages";
    public static bool IsValid(string? policy) => policy is Deadline or Stages;
}

public static class StageReminderModes
{
    public const string Off = "Off";
    public const string EachStage = "EachStage";
    public const string FirstStage = "FirstStage";
    public static bool IsValid(string? mode) => mode is Off or EachStage or FirstStage;
}

public static class PaymentDeadlineModes
{
    public const string Days = "Days";
    public const string Date = "Date";
    public const string Both = "Both";
    public static bool IsValid(string? mode) => mode is Days or Date or Both;
}
