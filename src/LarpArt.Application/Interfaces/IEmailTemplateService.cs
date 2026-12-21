using LarpArt.Domain.Entities;
using LarpArt.Localization;
namespace LarpArt.Application.Interfaces;

public record EmailContent(string Subject, string HtmlBody);

public record PaymentRequestData(
    string Subject,
    string IntroText,
    string Kontoinhaber,
    string Iban,
    string Bic,
    string? Bank,
    string? Verwendungszweck,
    int? DeadlineDays,
    string? FooterText,
    // Zahlungsziel der Veranstaltung (siehe ForEvent, PaymentDue.Compute). Ohne Veranstaltung nur die Tage der Vorlage.
    string? DeadlineMode = null,
    DateTime? DeadlineDate = null,
    DateTime? EventStart = null,
    bool DeadlineAlwaysShowDate = false,
    // Zahlungsarten der Veranstaltung (Event.AllowBankTransfer/AllowPayPal, siehe PaymentRecipientService):
    // PayPalMeName gesetzt = zusätzlich bzw. nur Link "Mit PayPal bezahlen"; BankTransfer false = keine Kontodaten zeigen.
    string? PayPalMeName = null,
    bool BankTransfer = true
)
{
    public bool HasBankTransfer => BankTransfer && !string.IsNullOrWhiteSpace(Iban);

    // PayPal-Link über den offenen Betrag; null ohne PayPal oder wenn nichts offen ist
    public string? PayPalUrl(decimal amountDue) => PayPalMeName != null && amountDue > 0 ? PayPalMe.Url(PayPalMeName, amountDue) : null;

    // Verwendungszweck aus der Vorlage (in der laufenden Sprache, wenn übersetzt) mit eingesetzten Platzhaltern. {{code}} ergibt hier die Ticketnummer (Kompatibilität
    // alter Vorlagen). Gilt für Überweisung und als Nachricht bei PayPal. Nur im SEPA-Zeichensatz (Sepa.Clean): Namen und Titel
    // setzen die Platzhalter ungeprüft ein, Übersetzungen und ältere Vorlagen können andere Zeichen enthalten.
    public string? Purpose(string firstName, string lastName, string eventTitle, decimal amountDue, string? deadline, string cryptCode, int? ticketNumber) =>
        string.IsNullOrWhiteSpace(Verwendungszweck) ? null : Sepa.Clean(L.Content(Verwendungszweck)
            .Replace("{{vorname}}", firstName)
            .Replace("{{nachname}}", lastName)
            .Replace("{{veranstaltung}}", eventTitle)
            .Replace("{{betrag}}", amountDue > 0 ? L.Money(amountDue) : "")
            .Replace("{{frist}}", deadline ?? "")
            .Replace("{{code}}", ticketNumber?.ToString() ?? cryptCode)
            .Replace("{{ticketnummer}}", ticketNumber?.ToString() ?? "")) is { Length: > 0 } purpose ? purpose : null;

    // Zahlungsziel der Veranstaltung; ist ihr Bereich "Zahlungsziel" aus, die Tage aus der Vorlage (EventModules.Deadline)
    public PaymentRequestData ForEvent(Event ev)
    {
        var d = EventModules.Deadline(ev);
        return this with
        {
            DeadlineMode = d.Mode,
            DeadlineDays = d.Days ?? DeadlineDays,
            DeadlineDate = d.Date,
            EventStart = ev.StartDate,
            DeadlineAlwaysShowDate = d.AlwaysShowDate,
        };
    }

    public PaymentDueDates DueDates(DateTime baseDate) => PaymentDue.Compute(baseDate, DeadlineMode, DeadlineDays, DeadlineDate, EventStart, DeadlineAlwaysShowDate);
}

public sealed record PaymentDueDates(DateTime? Goal, DateTime? FixedDeadline)
{
    // Der Tag, bis zu dem bezahlt sein soll: das Zahlungsziel gibt es nur, wenn es vor dem spätesten Zahlungseingang liegt.
    public DateTime? Effective => Goal ?? FixedDeadline;
}

public static class PaymentDue
{
    // Zahlungsziel einer Anmeldung, überall dieselbe Berechnung (Bestätigung, Zahlungsaufforderung, Infomails,
    // Überfällig-Markierung). baseDate ist der Beginn der Zahlungsfrist (Registration.PaymentPeriodStartedAt: Bestätigung
    // oder erste Zahlungsaufforderung von Hand), nicht das Anmeldedatum.
    //   Days: Goal = Anmeldung + Tage, höchstens bis zum Tag vor Eventbeginn (bezahlt sein soll vor dem Event).
    //   Date: FixedDeadline = eingetragenes Datum (spätester Zahlungseingang).
    //   Both: Zahlungsziel, höchstens bis zum spätesten Zahlungseingang. Liegt das Zahlungsziel früher, wird der
    //         Zahlungseingang nur mit alwaysShowDate genannt; sonst steht nur er in der Mail.
    // Wer erst nach der Grenze zur Zahlung aufgefordert wird, soll sofort zahlen (Fristbeginn).
    public static PaymentDueDates Compute(DateTime baseDate, string? mode, int? days, DateTime? fixedDate, DateTime? eventStart, bool alwaysShowDate = false)
    {
        var start = baseDate.Date;
        var goal = mode != PaymentDeadlineModes.Date && days.HasValue ? start.AddDays(days.Value) : (DateTime?)null;
        var deadline = mode is PaymentDeadlineModes.Date or PaymentDeadlineModes.Both ? fixedDate?.Date : null;
        if (deadline != null)
        {
            if (deadline < start) deadline = start;
            if (goal >= deadline) goal = null;
            return new(goal, goal == null || alwaysShowDate ? deadline : null);
        }
        if (goal != null && eventStart != null)
        {
            var limit = eventStart.Value.Date.AddDays(-1);
            if (goal > limit) goal = limit > start ? limit : start;
        }
        return new(goal, null);
    }

    public static PaymentDueDates ForEvent(Event ev, DateTime baseDate, int? templateDays)
    {
        var d = EventModules.Deadline(ev);
        return Compute(baseDate, d.Mode, d.Days ?? templateDays, d.Date, ev.StartDate, d.AlwaysShowDate);
    }

    // Zu spät zur Zahlung aufgefordert: nach dem spätesten Zahlungseingang oder, wenn keiner gilt, nach dem Tag vor Eventbeginn.
    public static bool RegisteredTooLate(Event ev, DateTime baseDate)
    {
        var d = EventModules.Deadline(ev);
        var limit = d.Mode is PaymentDeadlineModes.Date or PaymentDeadlineModes.Both && d.Date is { } date
            ? date.Date
            : ev.StartDate.Date.AddDays(-1);
        return baseDate.Date > limit;
    }
}

// Spätzahlerzuschlag: Entweder ist die Anmeldung im Verzug oder nicht. Der Betrag steht in der Veranstaltung, der Auslöser bestimmt
// nur, wann er fällig wird. Angewendet wird er von Hand. Wer zu spät zur Zahlung aufgefordert wird, zahlt ihn ab diesem Tag.
// Ohne Fristbeginn (paymentStart null: weder bestätigt noch zur Zahlung aufgefordert) ist nie ein Zuschlag fällig.
public static class LateFees
{
    public const string AfterDue = "AfterDue", AfterDeadline = "AfterDeadline", AtEventStart = "AtEventStart";
    public static bool IsValidTrigger(string? trigger) => trigger is AfterDue or AfterDeadline or AtEventStart;

    public static decimal? DueAmount(Event ev, EventParticipantCategory? category, DateTime? paymentStart, int? templateDays, DateTime today)
    {
        // Mit Preisstufen gibt es keinen Spätzahlerzuschlag (die Stufen ersetzen ihn)
        if (!ev.LateFeeEnabled || EventModules.PriceStagesOn(ev) || paymentStart is not { } start) return null;
        var amount = ev.LateFeePerCategory ? category?.LateFeeAmount : ev.LateFeeAmount;
        if (amount is not > 0) return null;

        var day = today.Date;
        var reached = ev.LateFeeTrigger switch
        {
            AtEventStart => day >= ev.StartDate.Date,
            AfterDeadline => EventModules.Deadline(ev) is { Mode: not PaymentDeadlineModes.Days, Date: { } deadline } && day > deadline.Date,
            _ => PaymentDue.ForEvent(ev, start, templateDays).Effective is { } due && (day > due || PaymentDue.RegisteredTooLate(ev, start)),
        };
        return reached ? amount : null;
    }
}

// Nur der Inhalt/Text der Zahlungsaufforderung (SiteSettings.PaymentRequestTemplateJson) —
// die Kontodaten (Kontoinhaber/Iban/Bic/Bank) kommen separat vom gewählten PaymentRecipient.
// Beides zusammen ergibt ein PaymentRequestData, siehe PaymentRecipientService.
public record PaymentRequestTextTemplate(
    string Subject,
    string IntroText,
    string? Verwendungszweck,
    int? DeadlineDays,
    string? FooterText
);

public record PriceItem(string Name, decimal Price);

// Preisstaffel einer Ticketart für die Zahlungsaufforderung (nur Events mit Preisstufen, solange der Preis nicht gesichert ist):
// ab der laufenden Stufe, Until = null ist "danach" (normaler Preis der Ticketart)
public record PriceStageLine(string? Label, DateOnly? Until, decimal? Price, bool Current);
public record PriceStageInfo(string CategoryName, IReadOnlyList<PriceStageLine> Lines);

// Eine Buchung in der Mail "Deine Zugangscodes" (Code vergessen? auf "Meine Buchung").
public record AccessCodeItem(string EventTitle, DateTime EventStart, string CryptCode, int? TicketNumber, string Status, string PortalUrl);

public interface IEmailTemplateService
{
    EmailContent RegistrationConfirmation(
        string eventTitle, string firstName, string cryptCode,
        string portalUrl, bool needsApplication, string applicationUrl, DateTime createdAt,
        int? ticketNumber = null, bool waitlisted = false, IReadOnlyList<string>? waitlistedAddons = null,
        bool eventApplication = false, string? siteName = null);

    /// <summary>Gibt null zurück wenn der Status keine E-Mail auslöst.</summary>
    EmailContent? StatusChange(
        string eventTitle, string firstName, string cryptCode,
        string status, string? transferNote, string portalUrl,
        string? applicationStatusLabel = null, int? ticketNumber = null, string? ticketCodeHtml = null);

    EmailContent ApplicationRequired(
        string eventTitle, string firstName, string characterType,
        string applicationUrl, string cryptCode, bool eventApplication = false);

    /// <summary>admission: bei einer Zusage true = gleich zugelassen, false = Zulassung noch offen; sonst null.
    /// applicationEventTitle: gesetzt bei einer Bewerbungsveranstaltung (Bewerbung um die Teilnahme, nicht für einen Charaktertyp).</summary>
    EmailContent ApplicationReview(
        string applicantName, string characterType, bool accepted,
        string? note, string? portalUrl, bool? admission = null, string? applicationEventTitle = null);

    /// <summary>Zulassung nach der Zusage: mit diesem Charakter nimmt die Person teil, in einer Bewerbungsveranstaltung
    /// (applicationEventTitle gesetzt) ist sie damit dabei.</summary>
    EmailContent ApplicationAdmitted(string applicantName, string? title, string characterType, string? portalUrl,
        string? applicationEventTitle = null);

    EmailContent ConfirmedEmail(
        string eventTitle, string firstName, string lastName, string cryptCode,
        string portalUrl,
        IReadOnlyList<PriceItem> priceItems,
        PaymentRequestData? payment,
        int? ticketNumber = null,
        decimal? paidAmount = null,
        decimal? vatPercent = null,
        DateTime? registrationDate = null,
        string? siteName = null);

    EmailContent RegistrationDeleted(
        string eventTitle, string firstName, string cryptCode);

    EmailContent EventInvitationEmail(
        string eventTitle, string eventSlug, string siteUrl,
        string? customMessage = null);

    EmailContent UserInvitationEmail(
        string invitationUrl, DateTime expiresAt, string? invitedByEmail = null);

    EmailContent PaymentRequest(
        string eventTitle, string firstName, string lastName, string cryptCode,
        string portalUrl,
        IReadOnlyList<PriceItem> priceItems,
        PaymentRequestData payment,
        int? ticketNumber = null,
        decimal? paidAmount = null,
        decimal? vatPercent = null,
        bool isTest = false,
        DateTime? registrationDate = null,
        PriceStageInfo? priceStages = null);

    /// <summary>Alle Buchungen einer E-Mail-Adresse mit Zugangscode und Direktlink ("Code vergessen?").</summary>
    EmailContent AccessCodes(string firstName, IReadOnlyList<AccessCodeItem> items);

    /// <summary>Einmaliger Download-Link zur DSGVO-Auskunft, angefordert auf "Meine Buchung".</summary>
    EmailContent DataExportLink(string firstName, string downloadUrl, DateTime expiresAtUtc);
}
