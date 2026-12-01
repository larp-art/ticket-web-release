using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Ablauf "E-Mail-Adresse ändern" mit echtem Identity (InMemory-DB, flüchtige DataProtection-Schlüssel):
// Passwort nötig, Adresse erst nach Klick auf den Link aus der Mail an die neue Adresse.
public class EmailChangeFlowTests : IDisposable
{
    private const string Password = "Richtig-Langes-Passwort-1";
    private readonly ServiceProvider _services;
    private readonly IEmailOutboxService _mail = Substitute.For<IEmailOutboxService>();
    private readonly List<(string To, string Subject, string Html)> _sent = [];
    private EmailSendException? _mailFailure;

    public EmailChangeFlowTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddHttpContextAccessor();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        _services = services.BuildServiceProvider();

        _mail.QueueAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(),
                Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(_ => _mailFailure)
            .AndDoes(c => _sent.Add((c.ArgAt<string>(0), c.ArgAt<string>(1), c.ArgAt<string>(2))));
    }

    public void Dispose() => _services.Dispose();

    // Jeder Zugriff in einem frischen Scope (eigener DbContext) — sonst liefert der Change-Tracker veraltete Werte.
    private UserManager<ApplicationUser> Users => _services.CreateScope().ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    private async Task<ApplicationUser> CreateUserAsync(string email)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, FirstName = "Anna", LastName = "Test" };
        var result = await Users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Description)));
        return user;
    }

    private AuthController Controller(Guid? userId = null)
    {
        var email = userId == null ? null : Users.FindByIdAsync(userId.ToString()!).GetAwaiter().GetResult()!.Email;
        var sp = _services.CreateScope().ServiceProvider;
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        if (userId != null)
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString()!), new Claim(ClaimTypes.Email, email!)], "test"));
        sp.GetRequiredService<IHttpContextAccessor>().HttpContext = httpContext;

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:SiteUrl"] = "https://example.org",
            ["Jwt:Secret"] = new string('x', 64),
            ["Jwt:Issuer"] = "test",
            ["Jwt:Audience"] = "test",
        }).Build();

        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<AppDbContext>();
        var twoFactor = new TwoFactorService(users, db, sp.GetRequiredService<IDataProtectionProvider>(),
            new MemoryCache(new MemoryCacheOptions()), _mail, TimeProvider.System);
        return new AuthController(
            users,
            sp.GetRequiredService<SignInManager<ApplicationUser>>(),
            _mail,
            db,
            twoFactor,
            new AuthTokenService(users, twoFactor, config),
            config,
            new LarpArt.Api.Telemetry.TelemetryRecorder(TimeProvider.System))
        { ControllerContext = new ControllerContext { HttpContext = httpContext } };
    }

    private static ConfirmEmailChangeRequest RequestFromMail(string html)
    {
        var href = WebUtility.HtmlDecode(Regex.Match(html, "href=\"([^\"]+)\"").Groups[1].Value);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(href).Query);
        return new ConfirmEmailChangeRequest(Guid.Parse(query["userId"]!), query["email"], query["token"]);
    }

    private async Task<ApplicationUser> ReloadAsync(Guid id) => (await Users.FindByIdAsync(id.ToString()))!;

    [Fact]
    public async Task ChangingEmail_WithoutPassword_IsRejected()
    {
        var user = await CreateUserAsync("anna@example.org");

        var result = await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Anna", "Test", "neu@example.org"));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("anna@example.org", (await ReloadAsync(user.Id)).Email);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task ChangingEmail_WhenTheMailFails_SavesTheNameAndReportsIt()
    {
        var user = await CreateUserAsync("anna@example.org");
        _mailFailure = new EmailSendException(EmailFailure.Server, "Interner Grund");

        var result = await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Neu", "Test", "neu@example.org", Password));

        var body = System.Text.Json.JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Contains("\"mailFailed\":true", body);
        Assert.Contains("\"pendingEmail\":null", body);
        Assert.DoesNotContain("Interner Grund", body);
        Assert.Equal("Neu", (await ReloadAsync(user.Id)).FirstName);
        Assert.Single(_sent);   // kein Hinweis an die bisherige Adresse, die Änderung läuft ja nicht
    }

    [Fact]
    public async Task ForgotPassword_AnswersTheSame_WithoutAccountAndWhenTheMailFails()
    {
        await CreateUserAsync("anna@example.org");
        _mailFailure = new EmailSendException(EmailFailure.Server, "Interner Grund");
        async Task<string> AnswerAsync(string email) => System.Text.Json.JsonSerializer.Serialize(
            Assert.IsType<OkObjectResult>(await Controller().ForgotPassword(new ForgotPasswordRequest(email))).Value);

        Assert.Equal(await AnswerAsync("niemand@example.org"), await AnswerAsync("anna@example.org"));
        Assert.Single(_sent);
    }

    [Fact]
    public async Task ChangingEmail_WithWrongPassword_IsRejected()
    {
        var user = await CreateUserAsync("anna@example.org");

        var result = await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Anna", "Test", "neu@example.org", "falsch-falsch-falsch"));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("anna@example.org", (await ReloadAsync(user.Id)).Email);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task ChangingEmail_ToTakenAddress_IsConflict()
    {
        await CreateUserAsync("belegt@example.org");
        var user = await CreateUserAsync("anna@example.org");

        var result = await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Anna", "Test", "Belegt@Example.org", Password));

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task ChangingOnlyTheName_NeedsNoPassword()
    {
        var user = await CreateUserAsync("anna@example.org");

        var result = await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Anne", "Neu", "anna@example.org"));

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("Anne", (await ReloadAsync(user.Id)).FirstName);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task ChangingEmail_TakesEffectOnlyAfterConfirmation()
    {
        var user = await CreateUserAsync("anna@example.org");
        var stampBefore = user.SecurityStamp;

        var result = await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Anna", "Test", "Neu@Example.org", Password));

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("anna@example.org", (await ReloadAsync(user.Id)).Email);
        var confirmMail = Assert.Single(_sent, m => m.To == "neu@example.org");
        var notice = Assert.Single(_sent, m => m.To == "anna@example.org");
        Assert.DoesNotContain("neu@example.org", notice.Html);

        var confirm = await Controller().ConfirmEmailChange(RequestFromMail(confirmMail.Html));

        Assert.IsType<OkObjectResult>(confirm);
        var changed = await ReloadAsync(user.Id);
        Assert.Equal("neu@example.org", changed.Email);
        Assert.Equal("neu@example.org", changed.UserName);
        Assert.True(changed.EmailConfirmed);
        Assert.NotEqual(stampBefore, changed.SecurityStamp);
    }

    [Fact]
    public async Task Confirmation_ForADifferentAddress_IsRejected()
    {
        var user = await CreateUserAsync("anna@example.org");
        await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Anna", "Test", "neu@example.org", Password));
        var request = RequestFromMail(_sent.Single(m => m.To == "neu@example.org").Html);

        var result = await Controller().ConfirmEmailChange(request with { Email = "angreifer@example.org" });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("anna@example.org", (await ReloadAsync(user.Id)).Email);
    }

    [Fact]
    public async Task Confirmation_AfterPasswordChange_IsRejected()
    {
        var user = await CreateUserAsync("anna@example.org");
        await Controller(user.Id).UpdateMe(new UpdateProfileRequest("Anna", "Test", "neu@example.org", Password));
        var request = RequestFromMail(_sent.Single(m => m.To == "neu@example.org").Html);
        var users = Users;
        var changed = await users.ChangePasswordAsync((await users.FindByIdAsync(user.Id.ToString()))!, Password, "Ganz-Anderes-Passwort-2");
        Assert.True(changed.Succeeded);

        var result = await Controller().ConfirmEmailChange(request);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("anna@example.org", (await ReloadAsync(user.Id)).Email);
    }
}
