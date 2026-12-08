using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Altes Bestellsystem: Seine Routen gibt es nicht mehr, die vorhandenen Daten bleiben. Beim Löschen eines Kontos zählen
// nur noch Bestellungen mit Tickets; leere gehen mit dem Konto.
public class UserDeletionTests : IDisposable
{
    private readonly ServiceProvider _services;

    public UserDeletionTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>().AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    // Frischer Scope je Zugriff, sonst liefert der Change-Tracker veraltete Werte
    private T Get<T>() where T : notnull => _services.CreateScope().ServiceProvider.GetRequiredService<T>();

    private async Task<ApplicationUser> CreateUserAsync(string email)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, FirstName = "Anna", LastName = "Test" };
        Assert.True((await Get<UserManager<ApplicationUser>>().CreateAsync(user)).Succeeded);
        return user;
    }

    private async Task<Order> AddOrderAsync(Guid userId, bool withTicket)
    {
        var db = Get<AppDbContext>();
        var order = new Order { Id = Guid.NewGuid(), UserId = userId, Status = OrderStatus.Confirmed };
        if (withTicket)
            order.Tickets.Add(new Ticket
            {
                Id = Guid.NewGuid(),
                TicketType = new TicketType { Id = Guid.NewGuid(), Name = "Spieler", EventId = Guid.NewGuid() },
            });
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    private async Task<IActionResult> DeleteAsync(Guid userId, params IAccountLifecycleHandler[] handlers)
    {
        var sp = _services.CreateScope().ServiceProvider;
        var ctrl = new AdminController(sp.GetRequiredService<UserManager<ApplicationUser>>(), sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
            sp.GetRequiredService<AppDbContext>(), Substitute.For<IExportService>(), Substitute.For<IEmailOutboxService>(),
            Substitute.For<IEmailTemplateService>(), null!, null!, null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "test")),
                },
            },
        };
        var deletion = new AccountDeletionService(sp.GetRequiredService<UserManager<ApplicationUser>>(), sp.GetRequiredService<AppDbContext>(),
            handlers, NullLogger<AccountDeletionService>.Instance);
        return await ctrl.DeleteUser(userId, deletion, default);
    }

    [Fact]
    public async Task Empty_orders_stay_when_an_addon_refuses_and_addons_are_not_asked_when_orders_block()
    {
        var empty = await CreateUserAsync("anna@example.com");
        await AddOrderAsync(empty.Id, withTicket: false);
        var blocked = await CreateUserAsync("berta@example.com");
        await AddOrderAsync(blocked.Id, withTicket: true);
        var addon = Substitute.For<IAccountLifecycleHandler>();
        addon.OnAccountDeletingAsync(default, default).ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("nein")));

        Assert.IsType<BadRequestObjectResult>(await DeleteAsync(empty.Id, addon));
        Assert.IsType<BadRequestObjectResult>(await DeleteAsync(blocked.Id, addon));

        Assert.Equal(2, await Get<AppDbContext>().Orders.CountAsync());
        Assert.Equal(2, await Get<AppDbContext>().Users.CountAsync());
        await addon.Received(1).OnAccountDeletingAsync(empty.Id, Arg.Any<CancellationToken>());
        await addon.DidNotReceive().OnAccountDeletingAsync(blocked.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Empty_orders_are_removed_together_with_the_account()
    {
        var user = await CreateUserAsync("anna@example.com");
        var other = await CreateUserAsync("berta@example.com");
        await AddOrderAsync(user.Id, withTicket: false);
        await AddOrderAsync(user.Id, withTicket: false);
        var foreign = await AddOrderAsync(other.Id, withTicket: false);

        Assert.IsType<NoContentResult>(await DeleteAsync(user.Id));

        Assert.Null(await Get<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString()));
        // Leere Bestellungen anderer Konten bleiben
        Assert.Equal(foreign.Id, (await Get<AppDbContext>().Orders.SingleAsync()).Id);
    }

    [Fact]
    public async Task Orders_with_tickets_still_block_and_nothing_is_removed()
    {
        var user = await CreateUserAsync("anna@example.com");
        await AddOrderAsync(user.Id, withTicket: false);
        await AddOrderAsync(user.Id, withTicket: true);

        var error = JsonSerializer.Serialize(Assert.IsType<BadRequestObjectResult>(await DeleteAsync(user.Id)).Value);

        Assert.Contains("1 Bestellung(en) und 0 Ticket-Bewerbung(en)", error);
        Assert.NotNull(await Get<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString()));
        Assert.Equal(2, await Get<AppDbContext>().Orders.CountAsync());
        Assert.Equal(1, await Get<AppDbContext>().Tickets.CountAsync());
    }

    [Fact]
    public async Task Old_applications_still_block()
    {
        var user = await CreateUserAsync("anna@example.com");
        await AddOrderAsync(user.Id, withTicket: false);
        var db = Get<AppDbContext>();
        db.TicketApplications.Add(new TicketApplication { Id = Guid.NewGuid(), UserId = user.Id, PrimaryTicketTypeId = Guid.NewGuid() });
        await db.SaveChangesAsync();

        Assert.IsType<BadRequestObjectResult>(await DeleteAsync(user.Id));
        Assert.Equal(1, await Get<AppDbContext>().Orders.CountAsync());
    }

    [Fact]
    public void Old_order_and_application_routes_are_gone()
    {
        var routes = typeof(AdminController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>().Select(r => r.Template
                .Replace("[controller]", t.Name[..^"Controller".Length], StringComparison.OrdinalIgnoreCase).ToLowerInvariant()))
            .ToList();
        Assert.Contains("api/admin", routes);
        Assert.DoesNotContain("api/tickets", routes);
        Assert.DoesNotContain("api/applications", routes);
    }
}
