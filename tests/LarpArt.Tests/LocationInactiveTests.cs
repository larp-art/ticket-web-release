using System.Security.Claims;
using LarpArt.Api.Controllers;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Locations inaktiv setzen: nur wer sie angelegt hat oder ein Admin; nur das Kennzeichen ändert sich, Daten bleiben.</summary>
public class LocationInactiveTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static readonly Guid Anna = Guid.NewGuid(), Ben = Guid.NewGuid();

    // SetInactive braucht weder Dateiablage noch Hub-Abgleich
    private LocationsController Controller(Guid user, bool admin = false)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()) };
        if (admin) claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        return new LocationsController(db, null!, null!, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } },
        };
    }

    private async Task<Location> AddAsync(Guid? createdBy)
    {
        var l = new Location { Id = Guid.NewGuid(), Name = "Burg", Address = "Burgweg 1", CreatedByUserId = createdBy };
        db.Locations.Add(l);
        await db.SaveChangesAsync();
        return l;
    }

    private async Task<bool> InactiveAsync(Guid id) => (await db.Locations.AsNoTracking().SingleAsync(l => l.Id == id)).Inactive;

    private static int? Status(IActionResult r) => r is ObjectResult o ? o.StatusCode : (r as StatusCodeResult)?.StatusCode;

    [Fact]
    public async Task Creator_can_set_inactive_and_active_again()
    {
        var burg = await AddAsync(Anna);
        Assert.IsType<NoContentResult>(await Controller(Anna).SetInactive(burg.Id, new LocationInactiveRequest(true), CancellationToken.None));
        Assert.True(await InactiveAsync(burg.Id));
        Assert.Equal("Burgweg 1", (await db.Locations.AsNoTracking().SingleAsync(l => l.Id == burg.Id)).Address);

        Assert.IsType<NoContentResult>(await Controller(Anna).SetInactive(burg.Id, new LocationInactiveRequest(false), CancellationToken.None));
        Assert.False(await InactiveAsync(burg.Id));
    }

    [Fact]
    public async Task Others_are_forbidden_admins_allowed()
    {
        var burg = await AddAsync(Anna);
        Assert.Equal(StatusCodes.Status403Forbidden, Status(await Controller(Ben).SetInactive(burg.Id, new LocationInactiveRequest(true), CancellationToken.None)));
        Assert.False(await InactiveAsync(burg.Id));

        Assert.IsType<NoContentResult>(await Controller(Ben, admin: true).SetInactive(burg.Id, new LocationInactiveRequest(true), CancellationToken.None));
        Assert.True(await InactiveAsync(burg.Id));
    }

    [Fact]
    public async Task Old_locations_without_creator_only_admins()
    {
        var alt = await AddAsync(null);
        Assert.Equal(StatusCodes.Status403Forbidden, Status(await Controller(Anna).SetInactive(alt.Id, new LocationInactiveRequest(true), CancellationToken.None)));
        Assert.IsType<NoContentResult>(await Controller(Anna, admin: true).SetInactive(alt.Id, new LocationInactiveRequest(true), CancellationToken.None));
    }

    [Fact]
    public async Task Author_name_for_all_email_only_for_admins()
    {
        db.Users.Add(new ApplicationUser { Id = Anna, UserName = "anna@test.local", Email = "anna@test.local", FirstName = "Anna", LastName = "Autorin" });
        await db.SaveChangesAsync();
        var burg = await AddAsync(Anna);

        var forBen = Assert.IsType<LocationAuthor>(Assert.IsType<OkObjectResult>(await Controller(Ben).Author(burg.Id, CancellationToken.None)).Value);
        Assert.Equal(new LocationAuthor(true, false, "Anna Autorin", null), forBen);

        var forAdmin = Assert.IsType<LocationAuthor>(Assert.IsType<OkObjectResult>(await Controller(Ben, admin: true).Author(burg.Id, CancellationToken.None)).Value);
        Assert.Equal(new LocationAuthor(true, false, "Anna Autorin", "anna@test.local"), forAdmin);

        var alt = await AddAsync(null);
        Assert.Equal(new LocationAuthor(false, false, null, null),
            Assert.IsType<OkObjectResult>(await Controller(Ben, admin: true).Author(alt.Id, CancellationToken.None)).Value);

        var weg = await AddAsync(Guid.NewGuid());
        Assert.Equal(new LocationAuthor(true, true, null, null),
            Assert.IsType<OkObjectResult>(await Controller(Ben).Author(weg.Id, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task Unknown_location_returns_not_found()
    {
        Assert.IsType<NotFoundResult>(await Controller(Anna, admin: true).SetInactive(Guid.NewGuid(), new LocationInactiveRequest(true), CancellationToken.None));
    }
}
