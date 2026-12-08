using System.Security.Claims;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

// Location-Berichte der Orga: Prüfung, Aufschlüsselung nach Location, Autor und Datum, nur Autor/Admin ändern.
public class LocationReportsTests : IDisposable
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static readonly Guid Anna = Guid.NewGuid(), Ben = Guid.NewGuid();
    private readonly Location burg = new() { Id = Guid.NewGuid(), Name = "Burg Falkenhorst" };
    private readonly Location heim = new() { Id = Guid.NewGuid(), Name = "Freizeitheim Mühlental" };

    public LocationReportsTests()
    {
        db.Locations.AddRange(burg, heim);
        db.Users.Add(new ApplicationUser { Id = Anna, UserName = "anna@x.de", Email = "anna@x.de", FirstName = "Anna", LastName = "Orga" });
        db.Users.Add(new ApplicationUser { Id = Ben, UserName = "ben@x.de", Email = "ben@x.de" });
        db.SaveChanges();
    }

    public void Dispose() => db.Dispose();

    private static LocationReportRequest Req(Guid location, string title = "Sommerlarp", DateOnly? from = null, DateOnly? to = null,
        int? overall = 4, int? idealMin = 40, int? idealMax = 80, List<LocationReportOptionRequest>? options = null) =>
        new(location, null, from ?? new DateOnly(2026, 6, 12), to, title, "Lief gut.", 65, idealMin, idealMax, null,
            overall, 5, 3, 4, null, 4, true, "Hausmeister gut erreichbar", "Bahnhof 4 km", null, null, null, options);

    private LocationReport Add(Location l, Guid author, DateOnly from, DateOnly? to = null, int? overall = null, bool? again = null)
    {
        var r = new LocationReport
        {
            Id = Guid.NewGuid(), LocationId = l.Id, AuthorUserId = author, VisitFrom = from, VisitTo = to, Title = "B",
            RatingOverall = overall, WouldBookAgain = again,
        };
        db.LocationReports.Add(r);
        db.SaveChanges();
        return r;
    }

    private LocationReportsController Controller(Guid user, bool admin = false)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()) };
        if (admin) claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        return new LocationReportsController(db)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } },
        };
    }

    [Fact]
    public void Valid_request_passes() => Assert.Null(LocationReports.Validate(Req(Guid.NewGuid())));

    [Theory]
    [InlineData("", 4, 40, 80, "Titel")]
    [InlineData("x", 6, 40, 80, "Bewertungen")]
    [InlineData("x", 0, 40, 80, "Bewertungen")]
    [InlineData("x", 4, 90, 80, "Idealbelegung")]
    [InlineData("x", 4, -1, 80, "Idealbelegung")]
    public void Invalid_requests_are_rejected(string title, int overall, int min, int max, string expected)
    {
        var error = LocationReports.Validate(Req(Guid.NewGuid(), title, overall: overall, idealMin: min, idealMax: max));
        Assert.NotNull(error);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void Visit_end_before_start_is_rejected() =>
        Assert.NotNull(LocationReports.Validate(Req(Guid.NewGuid(), from: new DateOnly(2026, 6, 12), to: new DateOnly(2026, 6, 10))));

    [Fact]
    public void Options_need_a_name_and_are_limited()
    {
        Assert.NotNull(LocationReports.Validate(Req(Guid.NewGuid(), options: [new(" ", "5 €", null, true)])));
        var many = Enumerable.Range(0, LocationReports.MaxOptions + 1).Select(i => new LocationReportOptionRequest($"O{i}", null, null, false)).ToList();
        Assert.NotNull(LocationReports.Validate(Req(Guid.NewGuid(), options: many)));
    }

    [Fact]
    public void Apply_trims_and_replaces_options()
    {
        var r = new LocationReport { Id = Guid.NewGuid() };
        r.Options.Add(new LocationReportOption { Name = "alt" });
        LocationReports.Apply(r, Req(burg.Id, "  Titel  ", options: [new(" Brennholz ", " 5 € je Ster ", "  ", true), new("Bettwäsche", null, null, false)]));
        Assert.Equal("Titel", r.Title);
        Assert.Equal(["Brennholz", "Bettwäsche"], r.Options.OrderBy(o => o.SortOrder).Select(o => o.Name));
        Assert.Equal("5 € je Ster", r.Options.First().Price);
        Assert.Null(r.Options.First().Notes);
    }

    [Fact]
    public void Filter_by_location_author_and_date()
    {
        Add(burg, Anna, new DateOnly(2025, 5, 1));
        Add(burg, Ben, new DateOnly(2026, 6, 12), new DateOnly(2026, 6, 15));
        Add(heim, Anna, new DateOnly(2026, 9, 3));
        int Count(LocationReportFilter f) => LocationReports.Filter(db.LocationReports, f).Count();

        Assert.Equal(2, Count(new(LocationId: burg.Id)));
        Assert.Equal(2, Count(new(AuthorId: Anna)));
        Assert.Equal(1, Count(new(LocationId: burg.Id, AuthorId: Anna)));
        Assert.Equal(2, Count(new(From: new DateOnly(2026, 1, 1))));
        Assert.Equal(1, Count(new(From: new DateOnly(2026, 1, 1), To: new DateOnly(2026, 6, 30))));
        // Aufenthalt über den Rand des Zeitraums zählt mit
        Assert.Equal(1, Count(new(From: new DateOnly(2026, 6, 14), To: new DateOnly(2026, 6, 14))));
    }

    [Fact]
    public void Summary_groups_by_location_author_year_and_month()
    {
        Add(burg, Anna, new DateOnly(2025, 5, 1), overall: 3, again: false);
        Add(burg, Ben, new DateOnly(2026, 6, 12), overall: 5, again: true);
        Add(heim, Anna, new DateOnly(2026, 6, 20), overall: 4);
        var all = db.LocationReports.ToList();
        var loc = new Dictionary<Guid, string> { [burg.Id] = burg.Name, [heim.Id] = heim.Name };
        var users = new Dictionary<Guid, string> { [Anna] = "Anna", [Ben] = "Ben" };
        List<LocationReportGroup> By(string g) => LocationReports.Summarize(all, g, id => loc[id], id => users[id]);

        var byLoc = By("location");
        Assert.Equal(["Burg Falkenhorst", "Freizeitheim Mühlental"], byLoc.Select(g => g.Label));
        Assert.Equal(2, byLoc[0].Count);
        Assert.Equal(4.0, byLoc[0].Ratings.Overall);
        Assert.Equal((1, 1), (byLoc[0].BookAgainYes, byLoc[0].BookAgainNo));
        Assert.Equal(new DateOnly(2025, 5, 1), byLoc[0].FirstVisit);

        Assert.Equal([("Anna", 2), ("Ben", 1)], By("author").Select(g => (g.Label, g.Count)));
        Assert.Equal([("2026", 2), ("2025", 1)], By("year").Select(g => (g.Key, g.Count)));
        Assert.Equal(["2026-06", "2025-05"], By("month").Select(g => g.Key));
    }

    [Fact]
    public async Task Author_is_the_current_user_and_others_cannot_change_it()
    {
        var created = await Controller(Anna).Create(Req(burg.Id), CancellationToken.None);
        Assert.IsType<ObjectResult>(created);
        var report = db.LocationReports.Single();
        Assert.Equal(Anna, report.AuthorUserId);

        var byBen = await Controller(Ben).Update(report.Id, Req(burg.Id, "Geändert"), CancellationToken.None);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(byBen).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await Controller(Ben).Delete(report.Id, CancellationToken.None)).StatusCode);

        // Autor ändert, Optionen werden ersetzt
        Assert.IsType<NoContentResult>(await Controller(Anna).Update(report.Id, Req(burg.Id, "Geändert", options: [new("Brennholz", "5 €", null, true)]), CancellationToken.None));
        db.ChangeTracker.Clear();
        var updated = db.LocationReports.Include(r => r.Options).Single();
        Assert.Equal("Geändert", updated.Title);
        Assert.Single(updated.Options);

        // Admin darf löschen
        Assert.IsType<NoContentResult>(await Controller(Ben, admin: true).Delete(report.Id, CancellationToken.None));
        Assert.Empty(db.LocationReports);
    }

    [Fact]
    public async Task Unknown_location_is_rejected()
    {
        var result = await Controller(Anna).Create(Req(Guid.NewGuid()), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(result);
    }
}
