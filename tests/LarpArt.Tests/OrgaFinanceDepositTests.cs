using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

// Orga-Finanzen: an der Tür kassierte Kaution ist keine Einnahme — nur was beim Auschecken einbehalten wird.
public class OrgaFinanceDepositTests
{
    [Fact]
    public async Task Deposit_IsNotIncome_UntilRetainedAtCheckOut()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var areaId = Guid.NewGuid();
        var ev = new Event { Id = Guid.NewGuid(), Title = "Con", Slug = "con", StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow.AddDays(2) };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 100m };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        db.OrgaAreaEvents.Add(new OrgaAreaEvent { AreaId = areaId, EventId = ev.Id });

        Registration Reg(decimal paid, decimal? deposit, decimal? returned) => new()
        {
            Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = cat.Id, FirstName = "A", LastName = "B", Email = "a@b.de",
            Status = "Paid", PaidAmount = paid, PaidDeposit = deposit, DepositReturned = returned, CryptCode = Guid.NewGuid().ToString("N"),
        };
        db.Registrations.AddRange(
            Reg(100, null, null),   // online bezahlt, keine Kaution
            Reg(120, 20, null),     // an der Tür, Kaution noch hinterlegt
            Reg(120, 20, 20),       // ausgecheckt, Kaution ganz zurück
            Reg(120, 20, 5));       // ausgecheckt, 15 € einbehalten
        await db.SaveChangesAsync();

        var summary = await new OrgaFinanceService(db).GetSummaryAsync(areaId, CancellationToken.None);
        var income = Assert.Single(summary.RegistrationIncome);

        Assert.Equal(60m, income.DepositCollected);
        Assert.Equal(25m, income.DepositReturned);
        Assert.Equal(15m, income.DepositRetained);
        Assert.Equal(20m, income.DepositHeld);
        Assert.Equal(400m + 15m, income.Paid);   // 460 bezahlt − 60 Kaution + 15 einbehalten
    }
}
