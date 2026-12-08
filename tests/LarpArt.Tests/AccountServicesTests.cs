using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

// Konto löschen mit Aufräumen der Addons und Konten-Abfrage für Addons (plugin-contracts 1.3.0), gleich wie in larp-art-base.
public class AccountServicesTests : IDisposable
{
    private readonly ServiceProvider _services;

    public AccountServicesTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(o =>
            {
                // Wie Program.cs
                o.Password.RequiredLength = 10;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireLowercase = false;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        _services = services.BuildServiceProvider();
        Scoped<RoleManager<IdentityRole<Guid>>>().CreateAsync(new IdentityRole<Guid>("Admin")).GetAwaiter().GetResult();
    }

    public void Dispose() => _services.Dispose();

    private T Scoped<T>() where T : notnull => _services.CreateScope().ServiceProvider.GetRequiredService<T>();

    private async Task<ApplicationUser> CreateUserAsync(string email, bool admin = false, string first = "Geralt", string last = "Riva")
    {
        var users = Scoped<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, FirstName = first, LastName = last };
        Assert.True((await users.CreateAsync(user, "passwort-1234")).Succeeded);
        if (admin) await users.AddToRoleAsync(user, "Admin");
        return user;
    }

    // Wie im Controller: Konto und Löschdienst teilen sich denselben Scope (DbContext).
    private async Task<string?> DeleteAsync(ApplicationUser user, params IAccountLifecycleHandler[] handlers)
    {
        var scope = _services.CreateScope().ServiceProvider;
        var users = scope.GetRequiredService<UserManager<ApplicationUser>>();
        var loaded = await users.FindByIdAsync(user.Id.ToString());
        return await new AccountDeletionService(users, scope.GetRequiredService<AppDbContext>(), handlers,
            NullLogger<AccountDeletionService>.Instance).DeleteAsync(loaded!, default);
    }

    private async Task<bool> ExistsAsync(Guid id) => await Scoped<UserManager<ApplicationUser>>().FindByIdAsync(id.ToString()) != null;

    private sealed class RecordingHandler(bool fail = false) : IAccountLifecycleHandler
    {
        public List<Guid> Calls { get; } = [];
        public Task OnAccountDeletingAsync(Guid userId, CancellationToken ct)
        {
            Calls.Add(userId);
            return fail ? throw new InvalidOperationException("Addon kaputt") : Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Delete_calls_every_addon_handler_then_removes_account()
    {
        var user = await CreateUserAsync("ciri@example.org");
        var a = new RecordingHandler();
        var b = new RecordingHandler();

        Assert.Null(await DeleteAsync(user, a, b));

        Assert.Equal([user.Id], a.Calls);
        Assert.Equal([user.Id], b.Calls);
        Assert.False(await ExistsAsync(user.Id));
    }

    [Fact]
    public async Task Failing_addon_handler_keeps_account()
    {
        var user = await CreateUserAsync("yen@example.org");

        var error = await DeleteAsync(user, new RecordingHandler(fail: true));

        Assert.NotNull(error);
        Assert.DoesNotContain("Addon kaputt", error);
        Assert.True(await ExistsAsync(user.Id));
        // Ohne das Problem klappt es beim nächsten Versuch
        Assert.Null(await DeleteAsync(user, new RecordingHandler()));
        Assert.False(await ExistsAsync(user.Id));
    }

    [Fact]
    public async Task Account_with_orders_is_kept_and_addons_are_not_asked_to_clean_up()
    {
        var user = await CreateUserAsync("triss@example.org");
        var db = Scoped<AppDbContext>();
        db.Orders.Add(new Order
        {
            Id = Guid.NewGuid(), UserId = user.Id,
            Tickets = [new Ticket { Id = Guid.NewGuid(), TicketType = new TicketType { Id = Guid.NewGuid(), Name = "Spieler", EventId = Guid.NewGuid() } }],
        });
        await db.SaveChangesAsync();
        var handler = new RecordingHandler();

        Assert.Contains("1 Bestellung(en)", await DeleteAsync(user, handler));

        Assert.Empty(handler.Calls);
        Assert.True(await ExistsAsync(user.Id));
    }

    [Fact]
    public async Task Last_admin_cannot_be_deleted_but_one_of_two_can()
    {
        var first = await CreateUserAsync("admin1@example.org", admin: true);
        var handler = new RecordingHandler();

        Assert.Equal(AccountDeletionService.LastAdminError, await DeleteAsync(first, handler));
        Assert.Empty(handler.Calls);
        Assert.True(await ExistsAsync(first.Id));

        await CreateUserAsync("admin2@example.org", admin: true);
        Assert.Null(await DeleteAsync(first, handler));
        Assert.False(await ExistsAsync(first.Id));
    }

    [Fact]
    public async Task Directory_finds_users_by_id_list_and_email()
    {
        var user = await CreateUserAsync("Rittersporn@Example.org", first: "Julian", last: "Pankratz");
        var directory = new HostUserDirectory(Scoped<AppDbContext>());

        var found = await directory.FindAsync(user.Id);
        Assert.NotNull(found);
        Assert.Equal("Julian Pankratz", found.DisplayName);

        var many = await directory.FindManyAsync([user.Id, Guid.NewGuid()]);
        Assert.Single(many);

        Assert.Equal(user.Id, (await directory.FindByEmailAsync(" rittersporn@example.org "))?.Id);
        Assert.Null(await directory.FindByEmailAsync("niemand@example.org"));
        Assert.Null(await directory.FindAsync(Guid.NewGuid()));
    }
}
