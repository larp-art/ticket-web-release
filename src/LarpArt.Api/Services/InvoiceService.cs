using System.Text.Json;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

// Einstellungen für Rechnungen und Quittungen (SiteSettings.InvoiceSettingsJson, Einstellungen → Tickets).
// Umsatzsteuer wird bewusst nicht berechnet — der Steuerhinweis ist nur ein Text auf dem PDF.
public sealed class InvoiceSettings
{
    public const string TaxNoteNone = "none", TaxNoteSmallBusiness = "smallBusiness", TaxNoteNonProfit = "nonProfit", TaxNoteCustom = "custom";
    static readonly string[] TaxNoteModes = [TaxNoteNone, TaxNoteSmallBusiness, TaxNoteNonProfit, TaxNoteCustom];
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool InvoicesEnabled { get; set; }
    public bool ReceiptsEnabled { get; set; }
    // Teilnehmende dürfen Rechnung bzw. Quittung selbst über "Meine Buchung" herunterladen
    public bool ParticipantDownload { get; set; }

    // Rechnungssteller
    public string? IssuerName { get; set; }
    public string? IssuerAddress { get; set; }
    public string? TaxNumber { get; set; }
    public string? VatId { get; set; }
    public string? Contact { get; set; }

    // Steuerhinweis: gewählte Vorlage (nur fürs Formular) und der Text, der auf dem PDF steht
    public string TaxNoteMode { get; set; } = TaxNoteNone;
    public string? TaxNote { get; set; }

    // Nummernkreis: Präfix + optional Jahr + fortlaufende Nummer, z. B. RE-2026-0001
    public string NumberPrefix { get; set; } = "RE-";
    public bool NumberIncludeYear { get; set; } = true;
    public int NumberDigits { get; set; } = 4;

    public string? FooterText { get; set; }
    // Logo aus Einstellungen → Website (Navigationsleiste, sonst Fußzeile)
    public bool ShowLogo { get; set; } = true;

    public static InvoiceSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return (JsonSerializer.Deserialize<InvoiceSettings>(json, Json) ?? new()).Normalize(); }
        catch (JsonException) { return new(); }
    }

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    // Eingaben bereinigen: leere Texte zu null, Längen begrenzen, unbekannte Vorlage = kein Steuerhinweis
    public InvoiceSettings Normalize()
    {
        IssuerName = Clean(IssuerName, 200);
        IssuerAddress = Clean(IssuerAddress, 500);
        TaxNumber = Clean(TaxNumber, 50);
        VatId = Clean(VatId, 50);
        Contact = Clean(Contact, 500);
        if (!TaxNoteModes.Contains(TaxNoteMode)) TaxNoteMode = TaxNoteNone;
        TaxNote = TaxNoteMode == TaxNoteNone ? null : Clean(TaxNote, 1000);
        NumberPrefix = (NumberPrefix ?? "").Trim();
        if (NumberPrefix.Length > 20) NumberPrefix = NumberPrefix[..20];
        NumberDigits = Math.Clamp(NumberDigits, 1, 8);
        FooterText = Clean(FooterText, 2000);
        return this;
    }

    static string? Clean(string? s, int max)
    {
        var t = s?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        return t.Length > max ? t[..max] : t;
    }
}

public static class InvoiceNumbering
{
    // Zählerzeile: das Jahr, wenn die Nummer es enthält, sonst 0 (ein Nummernkreis über alle Jahre)
    public static int CounterYear(InvoiceSettings s, DateTime localDate) => s.NumberIncludeYear ? localDate.Year : 0;

    public static string Format(InvoiceSettings s, int counterYear, int number)
    {
        var digits = number.ToString().PadLeft(s.NumberDigits, '0');
        return counterYear > 0 ? $"{s.NumberPrefix}{counterYear}-{digits}" : $"{s.NumberPrefix}{digits}";
    }
}

public record InvoiceLine(string Name, decimal Amount, bool IsDeposit = false);
public record InvoiceAmounts(List<InvoiceLine> Lines, decimal Total, decimal Paid, decimal Outstanding);

public record InvoiceIssuerDto(string? Name, string? Address, string? TaxNumber, string? VatId, string? Contact);
public record InvoiceRecipientDto(string Name, string? Address, string Email);
public record InvoiceEventDto(string Title, DateTime StartDate, DateTime EndDate);
public record InvoiceBankDto(string AccountHolder, string Iban, string? Bic, string? Bank, string? Reference);
public record ReceiptPaymentDto(decimal Received, decimal TowardsPrice, decimal Surcharge, decimal Deposit, string? Method);

// Daten für das PDF (entsteht im Browser, frontend/src/pages/admin/pdf/InvoiceDocument.tsx). Kind: "invoice" oder "receipt".
// Date ist bei der Rechnung das gespeicherte Rechnungsdatum, bei der Quittung der Tag des Ausstellens.
public record InvoiceDocumentDto(
    string Kind,
    string? InvoiceNumber,
    DateTime Date,
    InvoiceIssuerDto Issuer,
    string? LogoUrl,
    string? TaxNote,
    string? FooterText,
    InvoiceRecipientDto Recipient,
    InvoiceEventDto Event,
    int? TicketNumber,
    string? Category,
    string Status,
    List<InvoiceLine> Lines,
    decimal Total,
    decimal Paid,
    decimal Outstanding,
    DateTime? DueDate,
    InvoiceBankDto? Bank,
    ReceiptPaymentDto? Payment);

public record InvoiceResult(InvoiceDocumentDto? Document, string? Error)
{
    public static InvoiceResult Fail(string error) => new(null, error);
}

// Rechnungen und Quittungen zu einer Anmeldung. Positionen und Summen kommen aus derselben Preisberechnung wie
// Zahlungsaufforderung, Ticketverwaltung und Orga-Finanzen (RegistrationPricing.BuildPriceItems).
public class InvoiceService(AppDbContext db, IPaymentRecipientService paymentRecipients)
{
    // Eine neue Rechnungsnummer gibt es nur für bestätigte Buchungen; eine einmal erstellte Rechnung bleibt abrufbar.
    public static readonly string[] InvoiceableStatuses = ["Confirmed", "PartialPayment", "Paid"];
    // Sperrschlüssel für pg_advisory_xact_lock: Nummernvergabe läuft instanzweit nacheinander
    const long NumberLockKey = 0x4C41_5245_4E52; // "LARENR"

    public static string ErrorInvoicesDisabled => L.T("invoice.error.invoicesDisabled");
    public static string ErrorReceiptsDisabled => L.T("invoice.error.receiptsDisabled");
    public static string ErrorNoIssuer => L.T("invoice.error.noIssuer");
    public static string ErrorNotInvoiceable => L.T("invoice.error.notInvoiceable");
    public static string ErrorNothingPaid => L.T("invoice.error.nothingPaid");

    public async Task<InvoiceSettings> LoadSettingsAsync(CancellationToken ct)
    {
        var json = await db.SiteSettings.AsNoTracking().Select(s => s.InvoiceSettingsJson).FirstOrDefaultAsync(ct);
        return InvoiceSettings.Parse(json);
    }

    // Warum (noch) keine Rechnung möglich ist, null = möglich
    public static string? InvoiceProblem(InvoiceSettings s, Registration reg)
    {
        if (!s.InvoicesEnabled) return ErrorInvoicesDisabled;
        if (s.IssuerName == null) return ErrorNoIssuer;
        if (reg.InvoiceNumber == null && !InvoiceableStatuses.Contains(reg.Status)) return ErrorNotInvoiceable;
        return null;
    }

    // Warum keine Quittung möglich ist, null = möglich. Quittiert wird nur, was tatsächlich eingegangen ist.
    public static string? ReceiptProblem(InvoiceSettings s, Registration reg)
    {
        if (!s.ReceiptsEnabled) return ErrorReceiptsDisabled;
        if (s.IssuerName == null) return ErrorNoIssuer;
        if (reg.PaidAmount is not > 0) return ErrorNothingPaid;
        return null;
    }

    // Was "Meine Buchung" zum Herunterladen anbietet
    public static (bool Invoice, bool Receipt) PortalDocuments(InvoiceSettings s, Registration reg) =>
        !s.ParticipantDownload || reg.IsDeleted
            ? (false, false)
            : (InvoiceProblem(s, reg) == null, ReceiptProblem(s, reg) == null);

    // Positionen der Rechnung: die Preiszeilen der Zahlungsaufforderung (Ticket, Zusatzbuchungen, Rabatt, Spätzahlerzuschlag).
    // Wurde an der Tür bezahlt, waren Barzahlerzuschlag und Kaution Teil des geforderten Betrags (siehe MarkPaidAtCheckIn)
    // und stehen deshalb mit auf der Rechnung. Offen = Summe − Gezahlt, wie Restbetrag in Ticketverwaltung und Mails.
    public static InvoiceAmounts BuildAmounts(Registration reg, Event ev, IEnumerable<Guid>? selfServiceAddonIds)
    {
        var lines = RegistrationPricing.BuildPriceItems(reg, ev, selfServiceAddonIds)
            .Select(i => new InvoiceLine(i.Name, i.Price)).ToList();
        if (reg.PaidSurcharge is > 0) lines.Add(new InvoiceLine(L.T("invoice.line.cashSurcharge"), reg.PaidSurcharge.Value));
        if (reg.PaidDeposit is > 0) lines.Add(new InvoiceLine(L.T("invoice.line.deposit"), reg.PaidDeposit.Value, IsDeposit: true));
        var total = lines.Sum(l => l.Amount);
        var paid = reg.PaidAmount ?? 0;
        return new InvoiceAmounts(lines, total, paid, Math.Max(0, total - paid));
    }

    public Task<Registration?> LoadRegistrationAsync(Guid id, CancellationToken ct) =>
        Registrations().FirstOrDefaultAsync(r => r.Id == id, ct);

    // "Meine Buchung": Zugang per E-Mail-Adresse und Zugangscode wie GET /api/ticket-portal/my-booking
    public Task<Registration?> FindByAccessCodeAsync(string? email, string? code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(code)) return Task.FromResult<Registration?>(null);
        var e = email.Trim().ToLowerInvariant();
        var c = code.Trim().ToUpper();
        return Registrations().FirstOrDefaultAsync(r => r.Email == e && r.CryptCode == c && !r.IsDeleted, ct);
    }

    IQueryable<Registration> Registrations() => db.Registrations
        .Include(r => r.Event).ThenInclude(e => e.ParticipantCategories)
        .Include(r => r.Event).ThenInclude(e => e.AdditionalBookings);

    public async Task<InvoiceResult> CreateInvoiceAsync(Registration reg, InvoiceSettings settings, CancellationToken ct)
    {
        if (InvoiceProblem(settings, reg) is { } problem) return InvoiceResult.Fail(problem);
        await EnsureInvoiceNumberAsync(reg, settings, ct);

        var amounts = BuildAmounts(reg, reg.Event, await LoadSelfServiceAddonIdsAsync(reg.Id, ct));
        InvoiceBankDto? bank = null;
        DateTime? dueDate = null;
        if (amounts.Outstanding > 0 && reg.Status is not ("Cancelled" or "Transferred"))
        {
            var payment = await paymentRecipients.BuildPaymentRequestDataAsync(reg.ParticipantCategoryId, ct);
            if (payment != null)
            {
                payment = payment.ForEvent(reg.Event);
                if (reg.PaymentPeriodStartedAt is { } start) dueDate = payment.DueDates(start).Effective;
                bank = new InvoiceBankDto(payment.Kontoinhaber, payment.Iban, NullIfEmpty(payment.Bic), NullIfEmpty(payment.Bank),
                    NullIfEmpty(ReplacePurpose(payment.Verwendungszweck, reg, amounts.Outstanding)));
            }
        }
        return new InvoiceResult(await BuildDocumentAsync("invoice", reg.InvoiceDate!.Value, reg, settings, amounts, dueDate, bank, null, ct), null);
    }

    public async Task<InvoiceResult> CreateReceiptAsync(Registration reg, InvoiceSettings settings, CancellationToken ct)
    {
        if (ReceiptProblem(settings, reg) is { } problem) return InvoiceResult.Fail(problem);
        var amounts = BuildAmounts(reg, reg.Event, await LoadSelfServiceAddonIdsAsync(reg.Id, ct));
        var surcharge = reg.PaidSurcharge ?? 0;
        var deposit = reg.PaidDeposit ?? 0;
        // Zahlungsart ist nur bekannt, wenn am Check-In kassiert wurde (dann sind Zuschlag/Kaution gesetzt, ggf. 0)
        var method = reg.PaidSurcharge != null || reg.PaidDeposit != null ? L.T("invoice.paymentMethodOnSite") : null;
        var payment = new ReceiptPaymentDto(amounts.Paid, reg.PaidTowardsPrice ?? 0, surcharge, deposit, method);
        return new InvoiceResult(await BuildDocumentAsync("receipt", DateTime.UtcNow, reg, settings, amounts, null, null, payment, ct), null);
    }

    // Vergibt beim ersten Aufruf die nächste Nummer des Nummernkreises und speichert sie samt Rechnungsdatum an der Anmeldung.
    // Zähler und Nummer werden in einer Transaktion gespeichert (keine Lücken); die Advisory-Sperre lässt parallele Anfragen
    // nacheinander laufen, danach wird die Anmeldung neu gelesen — hat eine andere Anfrage schon eine Nummer vergeben, bleibt es bei ihr.
    public async Task EnsureInvoiceNumberAsync(Registration reg, InvoiceSettings settings, CancellationToken ct)
    {
        if (reg.InvoiceNumber != null) return;

        var relational = db.Database.IsRelational();
        await using var tx = relational ? await db.Database.BeginTransactionAsync(ct) : null;
        if (relational)
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({NumberLockKey})", ct);
            await db.Entry(reg).ReloadAsync(ct);
            if (reg.InvoiceNumber != null) { await tx!.CommitAsync(ct); return; }
        }

        var now = DateTime.UtcNow;
        var year = InvoiceNumbering.CounterYear(settings, BerlinTime.ToLocal(now));
        var counter = await db.InvoiceNumberCounters.FirstOrDefaultAsync(c => c.Year == year, ct);
        if (counter == null)
        {
            counter = new InvoiceNumberCounter { Year = year };
            db.InvoiceNumberCounters.Add(counter);
        }
        counter.LastNumber++;
        reg.InvoiceNumber = InvoiceNumbering.Format(settings, year, counter.LastNumber);
        reg.InvoiceDate = now;
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }

    async Task<InvoiceDocumentDto> BuildDocumentAsync(string kind, DateTime date, Registration reg, InvoiceSettings s, InvoiceAmounts amounts,
        DateTime? dueDate, InvoiceBankDto? bank, ReceiptPaymentDto? payment, CancellationToken ct)
    {
        string? logo = null;
        if (s.ShowLogo)
        {
            var branding = await db.SiteSettings.AsNoTracking().Select(x => new { x.NavbarLogoUrl, x.FooterLogoUrl }).FirstOrDefaultAsync(ct);
            logo = branding?.NavbarLogoUrl ?? branding?.FooterLogoUrl;
        }
        var ev = reg.Event;
        return new InvoiceDocumentDto(
            kind, reg.InvoiceNumber, date,
            new InvoiceIssuerDto(s.IssuerName, s.IssuerAddress, s.TaxNumber, s.VatId, s.Contact),
            logo, s.TaxNote == null ? null : L.Content(s.TaxNote), s.FooterText == null ? null : L.Content(s.FooterText),
            new InvoiceRecipientDto($"{reg.FirstName} {reg.LastName}".Trim(), NullIfEmpty(reg.Address?.Trim()), reg.Email),
            new InvoiceEventDto(EventText.Title(ev), ev.StartDate, ev.EndDate),
            reg.TicketNumber,
            ev.ParticipantCategories.FirstOrDefault(c => c.Id == reg.ParticipantCategoryId)?.Name is { } categoryName ? L.Content(categoryName) : null,
            reg.Status,
            amounts.Lines, amounts.Total, amounts.Paid, amounts.Outstanding,
            dueDate, bank, payment);
    }

    Task<List<Guid>> LoadSelfServiceAddonIdsAsync(Guid registrationId, CancellationToken ct) =>
        db.RegistrationAddons
            .Where(ra => ra.RegistrationId == registrationId && ra.Status == "Booked")
            .Select(ra => ra.AdditionalBookingId)
            .ToListAsync(ct);

    // Verwendungszweck der Zahlungsaufforderung mit denselben Platzhaltern wie in der Mail ({{code}} = Ticketnummer), nur im
    // SEPA-Zeichensatz wie dort
    static string? ReplacePurpose(string? template, Registration reg, decimal outstanding)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        var ticket = reg.TicketNumber?.ToString();
        return LarpArt.Application.Sepa.Clean(L.Content(template)
            .Replace("{{vorname}}", reg.FirstName)
            .Replace("{{nachname}}", reg.LastName)
            .Replace("{{veranstaltung}}", EventText.Title(reg.Event))
            .Replace("{{betrag}}", L.Money(outstanding))
            .Replace("{{frist}}", "")
            .Replace("{{code}}", ticket ?? reg.CryptCode)
            .Replace("{{ticketnummer}}", ticket ?? ""));
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

// Rechnungsjahr nach deutscher Zeit — sonst bekäme eine Rechnung kurz nach Mitternacht am 1. Januar noch das alte Jahr
static class BerlinTime
{
    static readonly TimeZoneInfo Zone = Find();

    static TimeZoneInfo Find()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }

    public static DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
}
