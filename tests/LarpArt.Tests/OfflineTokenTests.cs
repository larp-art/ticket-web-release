using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using LarpArt.Api.Authorization;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LarpArt.Tests;

// Offline-Token des alten Check-Ins: gilt wie das normale Anmeldetoken nur, solange Konto, Passwort und Rollen unverändert sind.
public class OfflineTokenTests : IDisposable
{
    private readonly ServiceProvider _services;

    public OfflineTokenTests()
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

    private UserManager<ApplicationUser> Users => _services.CreateScope().ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    private async Task<ApplicationUser> CreateUserAsync()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "tuer@example.com", Email = "tuer@example.com" };
        Assert.True((await Users.CreateAsync(user, "Richtig-Langes-Passwort-1")).Succeeded);
        return (await Users.FindByIdAsync(user.Id.ToString()))!;
    }

    private async Task ChangeAsync(Guid id, Func<UserManager<ApplicationUser>, ApplicationUser, Task<IdentityResult>> change)
    {
        var users = Users;
        Assert.True((await change(users, (await users.FindByIdAsync(id.ToString()))!)).Succeeded);
    }

    // Konto, wie es nach der Prüfung des normalen Anmeldetokens in der Anfrage steht
    private static ClaimsPrincipal SignedIn(ApplicationUser user, bool withStamp = true) => new(new ClaimsIdentity(
        new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Email, user.Email!),
            new Claim(ClaimTypes.Role, "CheckIn"),
        }.Concat(withStamp ? [new Claim("SecurityStamp", user.SecurityStamp!)] : []), "Bearer"));

    private static List<Claim> IssueOffline(ClaimsPrincipal user)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Jwt:OfflineSecret"] = new string('x', 40), ["Jwt:Issuer"] = "i", ["Jwt:Audience"] = "a" }).Build();
        return new JwtSecurityTokenHandler().ReadJwtToken(new OfflineTokenService(config).IssueOfflineToken(user)).Claims.ToList();
    }

    private async Task<bool> AcceptedAsync(IEnumerable<Claim> claims)
    {
        var http = new DefaultHttpContext { RequestServices = _services.CreateScope().ServiceProvider };
        var context = new TokenValidatedContext(http, new AuthenticationScheme("Offline", null, typeof(JwtBearerHandler)), new JwtBearerOptions())
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Offline")),
        };
        await TokenRevocation.CheckAsync(context);
        return context.Result?.Failure == null;
    }

    [Fact]
    public async Task Token_of_an_unchanged_account_is_accepted()
    {
        var user = await CreateUserAsync();
        var token = IssueOffline(SignedIn(user));
        Assert.True(await AcceptedAsync(token));
        Assert.Contains(token, c => c.Type == ClaimTypes.Role && c.Value == "CheckIn");
    }

    [Fact]
    public async Task Password_change_revokes_the_token_and_a_new_one_works()
    {
        var user = await CreateUserAsync();
        var token = IssueOffline(SignedIn(user));

        await ChangeAsync(user.Id, (users, u) => users.ChangePasswordAsync(u, "Richtig-Langes-Passwort-1", "Anderes-Langes-Passwort-2"));

        Assert.False(await AcceptedAsync(token));
        Assert.True(await AcceptedAsync(IssueOffline(SignedIn((await Users.FindByIdAsync(user.Id.ToString()))!))));
    }

    [Fact]
    public async Task New_security_stamp_after_a_role_change_revokes_the_token()
    {
        var user = await CreateUserAsync();
        var token = IssueOffline(SignedIn(user));
        await ChangeAsync(user.Id, (users, u) => users.UpdateSecurityStampAsync(u));
        Assert.False(await AcceptedAsync(token));
    }

    [Fact]
    public async Task Deleted_account_revokes_the_token()
    {
        var user = await CreateUserAsync();
        var token = IssueOffline(SignedIn(user));
        await ChangeAsync(user.Id, (users, u) => users.DeleteAsync(u));
        Assert.False(await AcceptedAsync(token));
    }

    [Fact]
    public async Task Tokens_without_a_security_stamp_are_rejected()
    {
        var user = await CreateUserAsync();
        // Vor dieser Änderung ausgestellt
        Assert.False(await AcceptedAsync(IssueOffline(SignedIn(user)).Where(c => c.Type != "SecurityStamp")));
        Assert.False(await AcceptedAsync(IssueOffline(SignedIn(user, withStamp: false))));

        // Auch wenn das Konto selbst keinen hat (leer passt nicht auf leer)
        var db = _services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();
        db.Users.Single(u => u.Id == user.Id).SecurityStamp = "";
        await db.SaveChangesAsync();
        Assert.False(await AcceptedAsync(IssueOffline(SignedIn(user, withStamp: false))));
    }

    // Eine Sperre nach falschen Passwörtern verhindert neue Anmeldungen, beendet aber (wie beim normalen Anmeldetoken) keine
    // laufenden. Sonst könnte jeder mit falschen Passwörtern den Check-In anhalten.
    [Fact]
    public async Task Lockout_after_wrong_passwords_does_not_end_running_sessions()
    {
        var user = await CreateUserAsync();
        var token = IssueOffline(SignedIn(user));
        await ChangeAsync(user.Id, (users, u) => users.SetLockoutEndDateAsync(u, DateTimeOffset.UtcNow.AddMinutes(15)));
        Assert.True(await AcceptedAsync(token));
    }
}
