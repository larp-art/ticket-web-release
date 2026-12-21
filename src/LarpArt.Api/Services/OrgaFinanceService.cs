using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

public record FinanceCategorySummary(Guid Id, string Name, string Kind, decimal? PlannedAmount, int SortOrder, decimal Actual);
// Paid = bezahlt ohne hinterlegte Kaution, aber mit einbehaltener Kaution. Kaution: an der Tür kassiert, beim Auschecken
// zurückgegeben bzw. einbehalten; der Rest liegt noch als Kaution vor.
public record FinanceEventIncome(Guid EventId, string Title, int Registrations, decimal Expected, decimal Paid,
    decimal DepositCollected = 0, decimal DepositReturned = 0, decimal DepositRetained = 0)
{
    public decimal DepositHeld => DepositCollected - DepositReturned - DepositRetained;
}
public record FinanceTotals(
    decimal PlannedIncome, decimal PlannedExpense,
    decimal OtherIncome, decimal Expense,
    decimal RegistrationExpected, decimal RegistrationPaid,
    decimal ActualIncome, decimal Balance, decimal ExpectedBalance);
public record FinanceSummary(List<FinanceCategorySummary> Categories, List<FinanceEventIncome> RegistrationIncome, FinanceTotals Totals);

// Auswertung eines Finanz-Themenbereichs. Einnahmen aus Anmeldungen werden live aus den dem
// Bereich zugeordneten Veranstaltungen gerechnet — mit derselben Preisberechnung wie
// Ticketverwaltung und Mails (RegistrationPricing). Gezählt werden aktive Anmeldungen
// (nicht gelöscht, nicht storniert/übertragen, nicht auf der Warteliste):
//   Soll = Summe der Endpreise, Ist = Summe der als bezahlt erfassten Beträge (PaidAmount) ohne Kaution —
//   die ist nur hinterlegt; was beim Auschecken einbehalten wird, zählt als Einnahme.
public class OrgaFinanceService(AppDbContext db)
{
    private static readonly string[] InactiveStatuses = ["Cancelled", "Transferred", "Waitlisted"];

    public async Task<FinanceSummary> GetSummaryAsync(Guid areaId, CancellationToken ct)
    {
        var categories = await db.OrgaFinanceCategories.AsNoTracking()
            .Where(c => c.AreaId == areaId).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);
        var entries = await db.OrgaFinanceEntries.AsNoTracking()
            .Where(e => e.AreaId == areaId)
            .Select(e => new { e.CategoryId, e.Kind, e.Amount }).ToListAsync(ct);
        var eventIds = await db.OrgaAreaEvents.AsNoTracking()
            .Where(x => x.AreaId == areaId).Select(x => x.EventId).ToListAsync(ct);

        var categorySummaries = categories.Select(c => new FinanceCategorySummary(
            c.Id, c.Name, c.Kind, c.PlannedAmount, c.SortOrder,
            entries.Where(e => e.CategoryId == c.Id).Sum(e => e.Amount))).ToList();

        var registrationIncome = await RegistrationIncomeAsync(eventIds, ct);

        var expense = entries.Where(e => e.Kind == "expense").Sum(e => e.Amount);
        var otherIncome = entries.Where(e => e.Kind == "income").Sum(e => e.Amount);
        var regExpected = registrationIncome.Sum(r => r.Expected);
        var regPaid = registrationIncome.Sum(r => r.Paid);
        var actualIncome = otherIncome + regPaid;

        var totals = new FinanceTotals(
            PlannedIncome: categories.Where(c => c.Kind == "income").Sum(c => c.PlannedAmount ?? 0),
            PlannedExpense: categories.Where(c => c.Kind == "expense").Sum(c => c.PlannedAmount ?? 0),
            OtherIncome: otherIncome,
            Expense: expense,
            RegistrationExpected: regExpected,
            RegistrationPaid: regPaid,
            ActualIncome: actualIncome,
            Balance: actualIncome - expense,
            // Wenn alle offenen Anmeldebeträge noch eingehen
            ExpectedBalance: otherIncome + Math.Max(regExpected, regPaid) - expense);

        return new FinanceSummary(categorySummaries, registrationIncome, totals);
    }

    private async Task<List<FinanceEventIncome>> RegistrationIncomeAsync(List<Guid> eventIds, CancellationToken ct)
    {
        if (eventIds.Count == 0) return [];

        var events = await db.Events.AsNoTracking()
            .Include(e => e.ParticipantCategories)
            .Include(e => e.AdditionalBookings)
            .Where(e => eventIds.Contains(e.Id))
            .OrderBy(e => e.StartDate)
            .ToListAsync(ct);
        var registrations = await db.Registrations.AsNoTracking()
            .Where(r => eventIds.Contains(r.EventId) && !r.IsDeleted && !InactiveStatuses.Contains(r.Status))
            .ToListAsync(ct);
        var regIds = registrations.Select(r => r.Id).ToList();
        var selfService = (await db.RegistrationAddons.AsNoTracking()
                .Where(a => regIds.Contains(a.RegistrationId) && a.Status == "Booked")
                .Select(a => new { a.RegistrationId, a.AdditionalBookingId })
                .ToListAsync(ct))
            .GroupBy(a => a.RegistrationId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.AdditionalBookingId).ToList());

        return events.Select(ev =>
        {
            var regs = registrations.Where(r => r.EventId == ev.Id).ToList();
            var expected = regs.Sum(r => RegistrationPricing
                .BuildPriceItems(r, ev, selfService.GetValueOrDefault(r.Id)).Sum(p => p.Price));
            var collected = regs.Sum(r => r.PaidDeposit ?? 0);
            var returned = regs.Sum(r => r.DepositReturned ?? 0);
            var retained = regs.Where(r => r.DepositReturned != null).Sum(r => (r.PaidDeposit ?? 0) - r.DepositReturned!.Value);
            var paid = regs.Sum(r => r.PaidAmount ?? 0) - collected + retained;
            return new FinanceEventIncome(ev.Id, ev.Title, regs.Count, expected, paid, collected, returned, retained);
        }).ToList();
    }
}
