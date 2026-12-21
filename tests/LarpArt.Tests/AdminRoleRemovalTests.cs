using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Admin-Rolle entziehen: nie sich selbst und nie dem letzten Admin, egal wie die Rolle in der Adresse geschrieben ist.
public class AdminRoleRemovalTests : IDisposable
{
    private readonly ServiceProvider _services;

    public AdminRoleRemovalTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>().AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();
        _services = services.BuildServiceProvider();
        foreach (var role in new[] { "Admin", "Editor" })
            Get<RoleManager<IdentityRole<Guid>>>().CreateAsync(new IdentityRole<Guid>(role)).GetAwaiter().GetResult();
    }

    public void Dispose() => _services.Dispose();

    // Frischer Scope je Zugriff, sonst liefert der Change-Tracker veraltete Werte
    private T Get<T>() where T : notnull => _services.CreateScope().ServiceProvider.GetRequiredService<T>();

    private async Task<ApplicationUser> CreateUserAsync(string email, params string[] roles)
    {
        var users = Get<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, FirstName = "Anna", LastName = "Test" };
        Assert.True((await users.CreateAsync(user)).Succeeded);
        foreach (var role in roles) Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    private async Task<bool> HasRoleAsync(ApplicationUser user, string role)
    {
        var users = Get<UserManager<ApplicationUser>>();
        return await users.IsInRoleAsync((await users.FindByIdAsync(user.Id.ToString()))!, role);
    }

    private async Task<string?> StampAsync(ApplicationUser user) =>
        (await Get<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString()))!.SecurityStamp;

    private async Task<IActionResult> RemoveAsync(Guid callerId, Guid userId, string role)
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
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, callerId.ToString())], "test")),
                },
            },
        };
        return await ctrl.RemoveRole(userId, role);
    }

    private static string Error(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(result).Value).GetProperty("error").GetString()!;

    [Theory]
    [InlineData("Admin")]
    [InlineData("admin")]
    [InlineData("ADMIN")]
    public async Task Admin_cannot_remove_own_admin_role_even_with_a_second_admin(string role)
    {
        var me = await CreateUserAsync("ich@example.com", "Admin");
        await CreateUserAsync("zweiter@example.com", "Admin");
        var stamp = await StampAsync(me);

        Assert.Contains("selbst", Error(await RemoveAsync(me.Id, me.Id, role)));

        Assert.True(await HasRoleAsync(me, "Admin"));
        // Abgelehnt heißt auch: keine Abmeldung
        Assert.Equal(stamp, await StampAsync(me));
    }

    // Aufrufer ist hier kein Admin mehr (z. B. gleichzeitig entzogen): Der letzte Admin bleibt trotzdem geschützt.
    [Theory]
    [InlineData("Admin")]
    [InlineData("admin")]
    [InlineData("ADMIN")]
    public async Task Last_admin_keeps_the_role_whatever_the_spelling(string role)
    {
        var caller = await CreateUserAsync("aufruf@example.com");
        var last = await CreateUserAsync("letzter@example.com", "Admin");

        Assert.Contains("einzige Admin", Error(await RemoveAsync(caller.Id, last.Id, role)));

        Assert.True(await HasRoleAsync(last, "Admin"));
    }

    [Fact]
    public async Task Another_admin_can_remove_the_admin_role()
    {
        var me = await CreateUserAsync("ich@example.com", "Admin");
        var other = await CreateUserAsync("zweiter@example.com", "Admin");
        var stamp = await StampAsync(other);

        Assert.IsType<NoContentResult>(await RemoveAsync(me.Id, other.Id, "Admin"));

        Assert.False(await HasRoleAsync(other, "Admin"));
        Assert.True(await HasRoleAsync(me, "Admin"));
        Assert.NotEqual(stamp, await StampAsync(other));
    }

    [Fact]
    public async Task Own_other_roles_can_still_be_removed()
    {
        var me = await CreateUserAsync("ich@example.com", "Admin", "Editor");

        Assert.IsType<NoContentResult>(await RemoveAsync(me.Id, me.Id, "Editor"));

        Assert.False(await HasRoleAsync(me, "Editor"));
        Assert.True(await HasRoleAsync(me, "Admin"));
    }
}
