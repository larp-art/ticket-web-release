using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

public enum PaymentOutcome
{
    /// <summary>Gebucht.</summary>
    Booked,
    /// <summary>Vorgangskennung war schon gebucht (gleiche Anmeldung, gleicher Betrag): nichts gebucht, keine Mail.</summary>
    Duplicate,
    /// <summary>Vorgangskennung gehört zu einer anderen Anmeldung oder einem anderen Betrag.</summary>
    OperationMismatch,
    NotFound,
    Forbidden,
}

/// <summary>Stand der Anmeldung nach dem Buchen bzw. bei einer bekannten Vorgangskennung der aktuelle.</summary>
public sealed record PaymentRecord(PaymentOutcome Outcome, string? Status = null, decimal PaidAmount = 0, decimal Total = 0)
{
    public decimal Outstanding => Total - PaidAmount;
}

/// <summary>
/// Eine Zahlung auf eine Anmeldung buchen: addiert den Betrag auf "Gezahlt", schreibt die Preisstufe fest
/// (<see cref="PaymentStageLock"/>), zieht den Status nach (Bezahlt bzw. Teilzahlung) und schickt die Status-Mail, wenn eine
/// Zahlung den Status hebt. Gemeinsam für "Zahlung erfassen" (RegistrationsController.RecordPayment, nach dessen Rechteprüfung)
/// und Zahlungen über Stripe (<see cref="StripePayments"/>).
/// <para>Mit Vorgangskennung bucht derselbe Vorgang auch bei Wiederholungen und gleichzeitigen Aufrufen nur einmal
/// (<see cref="PaymentOperation"/>, Id = Kennung).</para>
/// </summary>
public class RegistrationPayments(AppDbContext db, RegistrationMailer mailer)
{
    /// <param name="belongs">Gehört die Anmeldung zum Aufruf (z. B. zur Veranstaltung der Adresse)? Sonst "nicht gefunden".</param>
    /// <param name="authorize">Rechteprüfung an der geladenen Anmeldung; ohne Angabe bucht der Aufrufer in eigener Verantwortung.</param>
    /// <param name="note">Herkunft der Zahlung, steht am Vorgang (nur mit Vorgangskennung).</param>
    public async Task<PaymentRecord> RecordAsync(Guid registrationId, decimal amount, DateOnly? paidOn, Guid? operationId, CancellationToken ct,
        string? note = null, Func<Registration, bool>? belongs = null, Func<Registration, Task<bool>>? authorize = null)
    {
        // Zeilensperre bis zum Commit, erst danach lesen: Gleichzeitige Zahlungen auf dieselbe Anmeldung laufen nacheinander
        // und addieren sich (die InMemory-DB der Tests kennt weder Sperren noch Transaktionen).
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (tx != null) await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Registrations\" WHERE \"Id\" = {registrationId} FOR UPDATE", ct);

        var reg = await LoadWithEventAsync(registrationId, ct);
        if (reg == null || belongs?.Invoke(reg) == false) return new(PaymentOutcome.NotFound);
        var known = operationId is { } knownId
            ? await db.PaymentOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == knownId, ct)
            : null;
        if (reg.IsDeleted && known == null) return new(PaymentOutcome.NotFound);
        if (authorize != null && !await authorize(reg)) return new(PaymentOutcome.Forbidden);
        if (known != null) return await KnownOperationAsync(known, reg, amount, ct);

        var selfServiceIds = await mailer.SelfServiceAddonIdsAsync(reg.Id, ct);
        var paid = Math.Max(0, Math.Round((reg.PaidAmount ?? 0) + amount, 2));
        reg.PaidAmount = paid;
        // Preisstufen: Eingangstag der Zahlung entscheidet über den Preis, danach der Endpreis
        PaymentStageLock.Apply(reg, reg.Event!, selfServiceIds, PaymentStageLock.ReceivedOn(paidOn), decreased: amount < 0);
        var total = RegistrationPricing.BuildPriceItems(reg, reg.Event!, selfServiceIds).Sum(p => p.Price);

        var oldStatus = reg.Status;
        if (reg.Status is not ("Cancelled" or "Transferred" or "Waitlisted"))
        {
            var status = total > 0 && paid >= total ? "Paid"
                : paid > 0 ? "PartialPayment"
                : reg.Status is "Paid" or "PartialPayment" ? "Confirmed" : reg.Status;
            if (status != reg.Status) reg.UpdateStatus(status);
        }
        if (operationId is { } id)
            db.PaymentOperations.Add(new PaymentOperation
            {
                Id = id, RegistrationId = reg.Id, Amount = Math.Round(amount, 2), Note = CleanNote(note),
            });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (tx != null && operationId != null)
        {
            // Dieselbe Kennung wurde gleichzeitig für eine andere Anmeldung gebucht (bei derselben wartet die Zeilensperre)
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            var other = await db.PaymentOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == operationId, ct);
            if (other == null || await LoadWithEventAsync(registrationId, ct) is not { } current) throw;
            return await KnownOperationAsync(other, current, amount, ct);
        }
        // Ab hier ohne das Token der Anfrage: Bricht der Aufrufer ab, gilt die Buchung trotzdem, dann gehört auch die Mail dazu
        if (tx != null) await tx.CommitAsync(CancellationToken.None);

        // Mail nur, wenn eine Zahlung den Status hebt (nicht bei Korrekturen)
        if (amount > 0 && reg.Status != oldStatus && reg.Status is "Paid" or "PartialPayment")
            await mailer.QueueStatusEmailAsync(reg, CancellationToken.None);

        return new(PaymentOutcome.Booked, reg.Status, paid, total);
    }

    private static string? CleanNote(string? note)
    {
        var text = note?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length > PaymentOperation.MaxNoteLength ? text[..PaymentOperation.MaxNoteLength] : text;
    }

    private Task<Registration?> LoadWithEventAsync(Guid id, CancellationToken ct) => db.Registrations
        .Include(r => r.Event).ThenInclude(e => e.ParticipantCategories)
        .Include(r => r.Event).ThenInclude(e => e.AdditionalBookings)
        .FirstOrDefaultAsync(r => r.Id == id, ct);

    // Bekannte Vorgangskennung: nichts buchen, keine Mail. Passt sie zu Anmeldung und Betrag, kommt der aktuelle Stand zurück.
    private async Task<PaymentRecord> KnownOperationAsync(PaymentOperation known, Registration reg, decimal amount, CancellationToken ct)
    {
        if (known.RegistrationId != reg.Id || known.Amount != Math.Round(amount, 2))
            return new(PaymentOutcome.OperationMismatch);
        var total = RegistrationPricing.BuildPriceItems(reg, reg.Event!, await mailer.SelfServiceAddonIdsAsync(reg.Id, ct)).Sum(p => p.Price);
        return new(PaymentOutcome.Duplicate, reg.Status, reg.PaidAmount ?? 0, total);
    }
}
