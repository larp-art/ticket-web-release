using LarpArt.Api.Controllers;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Öffentliche Veranstaltungsliste: vergangene Veranstaltungen nur, wenn die Instanz sie zeigt (Konfiguration → Events)
public class PastEventsTests
{
    static async Task<List<string>> Published(bool? showPast)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        if (showPast is { } show) db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), ShowPastEvents = show });
        var today = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
        db.Events.AddRange(
            new Event { Id = Guid.NewGuid(), Title = "Alt", Slug = "alt", IsPublished = true, StartDate = today.AddDays(-30), EndDate = today.AddDays(-28) },
            new Event { Id = Guid.NewGuid(), Title = "Läuft", Slug = "laeuft", IsPublished = true, StartDate = today.AddDays(-1), EndDate = today.AddDays(1) },
            new Event { Id = Guid.NewGuid(), Title = "Kommt", Slug = "kommt", IsPublished = true, StartDate = today.AddDays(30), EndDate = today.AddDays(32) });
        await db.SaveChangesAsync();
        var ctrl = new EventsController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IEmailTemplateService>(), Substitute.For<IConfiguration>(), Substitute.For<LarpArt.Application.IPermissionService>());
        // Die Liste liefert nur ausgewählte Felder (keine Entität), hier zählen die Titel
        var items = Assert.IsAssignableFrom<IEnumerable<object>>(Assert.IsType<OkObjectResult>(await ctrl.GetPublished(default)).Value);
        return items.Select(o => (string)o.GetType().GetProperty("Title")!.GetValue(o)!).ToList();
    }

    [Theory]
    [InlineData(null)]    // ohne Einstellung: wie bisher alle
    [InlineData(true)]
    public async Task PastEventsShown_ByDefaultAndWhenEnabled(bool? showPast) =>
        Assert.Equal(new[] { "Alt", "Läuft", "Kommt" }, await Published(showPast));

    [Fact]
    public async Task PastEventsHidden_WhenDisabled() =>
        Assert.Equal(new[] { "Läuft", "Kommt" }, await Published(false));
}
