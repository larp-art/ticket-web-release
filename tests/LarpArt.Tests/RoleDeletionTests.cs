using LarpArt.Api.Controllers;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Rolle löschen: Die Rolle darf in ausgestellten Tokens nicht weitergelten, und es gibt keine halben Zustände.</summary>
public class RoleDeletionTests : IDisposable
{
    private const string Role = "Redaktion";
    private readonly ServiceProvider _services;
    private readonly FailingSave _failingSave = new();

    public RoleDeletionTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName).AddInterceptors(_failingSave));
        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>().AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public Exception? Error { get; set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default) =>
            Error != null ? throw Error : ValueTask.FromResult(result);
    }

    private T Scoped<T>() where T : notnull => _services.CreateScope().ServiceProvider.GetRequiredService<T>();

    private RolesController Controller()
    {
        var sp = _services.CreateScope().ServiceProvider;
        return new RolesController(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
            NullLogger<RolesController>.Instance);
    }

    private async Task<ApplicationUser> CreateUserAsync(string email, params string[] roles)
    {
        var sp = _services.CreateScope().ServiceProvider;
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "Anna", LastName = "Test" };
        Assert.True((await users.CreateAsync(user, "Ein-sicheres-Passwort-1")).Succeeded);
        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role)) await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        return user;
    }

    private async Task<(string? Security, string? Concurrency)> StampsAsync(Guid id)
    {
        var user = await Scoped<AppDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == id);
        return (user.SecurityStamp, user.ConcurrencyStamp);
    }

    private async Task AddConfigAsync()
    {
        var db = Scoped<AppDbContext>();
        db.RoleConfigs.Add(new RoleConfig { RoleName = Role, Description = "Schreibt Texte" });
        foreach (var role in new[] { Role, "Editor" })
        {
            db.TicketTypePermissions.Add(new TicketTypePermission { CategoryId = Guid.NewGuid(), RoleName = role, CanView = true });
            db.EventAccesses.Add(new EventAccess { EventId = Guid.NewGuid(), RoleName = role, Rights = EventRights.Tickets });
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Delete_renews_security_stamp_of_members_only()
    {
        var member = await CreateUserAsync("mitglied@example.com", Role, "Editor");
        var second = await CreateUserAsync("zwei@example.com", Role);
        var other = await CreateUserAsync("andere@example.com", "Editor");
        await AddConfigAsync();
        var (memberBefore, secondBefore, otherBefore) = (await StampsAsync(member.Id), await StampsAsync(second.Id), await StampsAsync(other.Id));

        // Anders geschrieben, trotzdem dieselbe Rolle — Beschreibung, Rechte und Freigaben müssen mit weg.
        Assert.IsType<NoContentResult>(await Controller().Delete(Role.ToLowerInvariant(), default));

        foreach (var (id, before) in new[] { (member.Id, memberBefore), (second.Id, secondBefore) })
        {
            var after = await StampsAsync(id);
            Assert.False(string.IsNullOrEmpty(after.Security));
            Assert.NotEqual(before.Security, after.Security);
            Assert.NotEqual(before.Concurrency, after.Concurrency);
        }
        Assert.Equal(otherBefore, await StampsAsync(other.Id));
        var db = Scoped<AppDbContext>();
        Assert.Equal(["Editor"], await db.Roles.Select(r => r.Name).ToListAsync());
        Assert.Empty(await db.RoleConfigs.ToListAsync());
        Assert.Equal(["Editor"], await db.TicketTypePermissions.Select(p => p.RoleName).ToListAsync());
        Assert.Equal(["Editor"], await db.EventAccesses.Select(a => a.RoleName!).ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_delete_returns_409_and_changes_nothing(bool concurrency)
    {
        var member = await CreateUserAsync("mitglied@example.com", Role);
        await AddConfigAsync();
        var before = await StampsAsync(member.Id);

        _failingSave.Error = concurrency ? new DbUpdateConcurrencyException("gleichzeitig geändert") : new DbUpdateException("Datenbank sagt nein");
        var conflict = Assert.IsType<ConflictObjectResult>(await Controller().Delete(Role, default));
        _failingSave.Error = null;

        Assert.Contains("nicht gelöscht", conflict.Value!.ToString());
        Assert.Equal(before, await StampsAsync(member.Id));
        var db = Scoped<AppDbContext>();
        Assert.True(await db.Roles.AnyAsync(r => r.Name == Role));
        Assert.Single(await db.RoleConfigs.ToListAsync());
        Assert.Equal(2, await db.TicketTypePermissions.CountAsync());
        Assert.Equal(2, await db.EventAccesses.CountAsync());
        Assert.True(await Scoped<UserManager<ApplicationUser>>().IsInRoleAsync((await db.Users.FindAsync(member.Id))!, Role));
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("admin")]
    public async Task Protected_roles_stay_and_nobody_is_logged_out(string name)
    {
        var user = await CreateUserAsync("admin@example.com", "Admin");
        var before = await StampsAsync(user.Id);

        Assert.IsType<BadRequestObjectResult>(await Controller().Delete(name, default));

        Assert.Equal(before, await StampsAsync(user.Id));
        Assert.Equal(1, await Scoped<AppDbContext>().Roles.CountAsync());
    }

    [Fact]
    public async Task Unknown_role_returns_404() => Assert.IsType<NotFoundResult>(await Controller().Delete("gibt-es-nicht", default));
}
