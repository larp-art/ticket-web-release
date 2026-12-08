using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LarpArt.Api;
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

public class TotpTests
{
    // RFC 6238, Anhang B (SHA-1, Schlüssel "12345678901234567890"); die Prüfwerte dort sind 8-stellig, 6-stellig = die letzten 6.
    static readonly byte[] RfcSecret = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    public void Code_MatchesRfc6238(long unixSeconds, string expected) =>
        Assert.Equal(expected, Totp.Code(RfcSecret, unixSeconds / Totp.StepSeconds));

    [Fact]
    public void Verify_AcceptsOneStepDrift_AndRejectsUsedSteps()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var step = Totp.CurrentStep(now);
        Assert.Equal(step - 1, Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 1), now));
        Assert.Equal(step + 1, Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step + 1), now));
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 2), now));
        // Schon verwendeter Zeitschritt gilt nicht mehr (Wiederholungsschutz).
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step), now, lastUsedStep: step));
        Assert.Equal(step, Totp.Verify(RfcSecret, "  " + Totp.Code(RfcSecret, step)[..3] + " " + Totp.Code(RfcSecret, step)[3..], now));
        Assert.Null(Totp.Verify(RfcSecret, "12345a", now));
    }

    [Fact]
    public void Base32_RoundTripsAndMatchesKnownValue()
    {
        var bytes = Encoding.ASCII.GetBytes("Hello!").Concat(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }).ToArray();
        Assert.Equal("JBSWY3DPEHPK3PXP", Base32.Encode(bytes));
        Assert.Equal(bytes, Base32.Decode("jbsw y3dp ehpk 3pxp"));
        var random = Totp.NewSecret();
        Assert.Equal(random, Base32.Decode(Base32.Encode(random)));
        Assert.Equal("JBSW Y3DP EHPK 3PXP", Base32.Grouped("JBSWY3DPEHPK3PXP"));
    }

    [Fact]
    public void OtpAuthUri_HasIssuerAndStandardParameters()
    {
        var uri = Totp.OtpAuthUri("Haus Cerwyn", "anna@example.org", RfcSecret);
        Assert.StartsWith("otpauth://totp/Haus%20Cerwyn:anna%40example.org?secret=", uri);
        Assert.Contains("&issuer=Haus%20Cerwyn&algorithm=SHA1&digits=6&period=30", uri);
    }
}

// Ablauf der Zwei-Faktor-Anmeldung mit echtem Identity (InMemory-DB, flüchtige DataProtection-Schlüssel) und steuerbarer Uhr.
public class TwoFactorFlowTests : IDisposable
{
    private const string Password = "Richtig-Langes-Passwort-1";
    private readonly ServiceProvider _services;
    private readonly IEmailOutboxService _mail = Substitute.For<IEmailOutboxService>();
    private readonly List<(string To, string Subject, string Html)> _sent = [];
    private EmailSendException? _mailFailure;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly FakeTime _time = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
    private readonly IConfiguration _config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Email:SiteUrl"] = "https://example.org",
        ["Jwt:Secret"] = new string('x', 64),
        ["Jwt:Issuer"] = "test",
        ["Jwt:Audience"] = "test",
    }).Build();

    public TwoFactorFlowTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddHttpContextAccessor();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(o =>
            {
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        _services = services.BuildServiceProvider();

        _mail.QueueAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(),
                Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(_ => _mailFailure)
            .AndDoes(c => _sent.Add((c.ArgAt<string>(0), c.ArgAt<string>(1), c.ArgAt<string>(2))));
    }

    public void Dispose()
    {
        _services.Dispose();
        _cache.Dispose();
    }

    sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private UserManager<ApplicationUser> Users => _services.CreateScope().ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    private async Task<ApplicationUser> CreateUserAsync(string email = "anna@example.org", string? role = null)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, FirstName = "Anna", LastName = "Test" };
        var um = Users;
        Assert.True((await um.CreateAsync(user, Password)).Succeeded);
        if (role != null)
        {
            var roles = _services.CreateScope().ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new IdentityRole<Guid>(role));
            await um.AddToRoleAsync(user, role);
        }
        return user;
    }

    private (TwoFactorService Service, AuthTokenService Tokens, IServiceProvider Sp, DefaultHttpContext Http) Scope(Guid? userId)
    {
        var sp = _services.CreateScope().ServiceProvider;
        var http = new DefaultHttpContext { RequestServices = sp };
        if (userId != null)
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString()!)], "test"));
        sp.GetRequiredService<IHttpContextAccessor>().HttpContext = http;
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var service = new TwoFactorService(users, sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<IDataProtectionProvider>(),
            _cache, _mail, _time);
        return (service, new AuthTokenService(users, service, _config), sp, http);
    }

    private AuthController Auth()
    {
        var (service, tokens, sp, http) = Scope(null);
        return new AuthController(sp.GetRequiredService<UserManager<ApplicationUser>>(), sp.GetRequiredService<SignInManager<ApplicationUser>>(),
            _mail, sp.GetRequiredService<AppDbContext>(), service, tokens, _config, new LarpArt.Api.Telemetry.TelemetryRecorder(TimeProvider.System))
        { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private TwoFactorController Settings(Guid userId)
    {
        var (service, tokens, sp, http) = Scope(userId);
        return new TwoFactorController(sp.GetRequiredService<UserManager<ApplicationUser>>(), sp.GetRequiredService<SignInManager<ApplicationUser>>(),
            service, tokens, sp.GetRequiredService<AppDbContext>())
        { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static JsonElement Body(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value, JsonSerializerOptions.Web);

    private static int Status(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => throw new InvalidOperationException(result.GetType().Name),
    };

    /// <summary>App einrichten wie im Browser: Passwort → Schlüssel → Code aus der "App". Gibt Schlüssel und Wiederherstellungscodes.</summary>
    private async Task<(byte[] Secret, string[] RecoveryCodes)> EnableAppAsync(Guid userId)
    {
        var start = Body(await Settings(userId).StartApp(new PasswordConfirmRequest(Password)));
        var secret = Base32.Decode(start.GetProperty("secret").GetString()!);
        Assert.StartsWith("otpauth://totp/", start.GetProperty("uri").GetString());
        Assert.StartsWith("<svg", start.GetProperty("qrSvg").GetString());

        var confirm = await Settings(userId).ConfirmApp(new CodeRequest(Totp.Code(secret, Totp.CurrentStep(_time.Now))));
        var body = Body(confirm);
        Assert.False(string.IsNullOrEmpty(body.GetProperty("token").GetString()));
        var codes = body.GetProperty("recoveryCodes").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(TwoFactorService.RecoveryCodeCount, codes.Length);
        return (secret, codes);
    }

    private async Task<JsonElement> LoginAsync(string email = "anna@example.org", string? deviceToken = null)
    {
        var result = await Auth().Login(new LoginRequest(email, Password, deviceToken), CancellationToken.None);
        Assert.Equal(200, Status(result));
        return Body(result);
    }

    private static string CurrentCode(byte[] secret, DateTimeOffset now) => Totp.Code(secret, Totp.CurrentStep(now));

    [Fact]
    public async Task EmailCode_FailedMail_IsReported_AndCanBeRequestedAgainAtOnce()
    {
        var user = await CreateUserAsync();
        _mailFailure = new EmailSendException(EmailFailure.Server, "Interner Grund");
        Assert.Equal(503, Status(await Settings(user.Id).StartEmail(new PasswordConfirmRequest(Password))));

        _mailFailure = null;
        Assert.Equal(200, Status(await Settings(user.Id).StartEmail(new PasswordConfirmRequest(Password))));
        var setupCode = System.Text.RegularExpressions.Regex.Match(_sent[^1].Html, @"\b\d{6}\b").Value;
        Assert.Equal(200, Status(await Settings(user.Id).ConfirmEmail(new CodeRequest(setupCode))));

        _mailFailure = new EmailSendException(EmailFailure.Server, "Interner Grund");
        var login = await LoginAsync();
        Assert.True(login.GetProperty("codeMailFailed").GetBoolean());
        var challenge = login.GetProperty("challenge").GetString()!;
        var before = _sent.Count;
        for (var i = 0; i < 4; i++)
        {
            var failed = await Auth().ResendTwoFactorCode(new TwoFactorResendRequest(challenge));
            Assert.Equal((503, "mail_failed"), (Status(failed), Body(failed).GetProperty("code").GetString()));
        }
        Assert.Equal(before + 4, _sent.Count);

        // Sobald es wieder geht, sofort (ohne 30 Sekunden Wartezeit); danach greift sie wie gewohnt
        _mailFailure = null;
        Assert.Equal(204, Status(await Auth().ResendTwoFactorCode(new TwoFactorResendRequest(challenge))));
        Assert.Equal(400, Status(await Auth().ResendTwoFactorCode(new TwoFactorResendRequest(challenge))));
        var code = System.Text.RegularExpressions.Regex.Match(_sent[^1].Html, @"\b\d{6}\b").Value;
        Assert.Equal(200, Status(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, code), CancellationToken.None)));
    }

    [Fact]
    public async Task WithoutTwoFactor_LoginReturnsTokenDirectly()
    {
        await CreateUserAsync();
        var body = await LoginAsync();
        Assert.False(string.IsNullOrEmpty(body.GetProperty("token").GetString()));
        Assert.False(body.GetProperty("requiresTwoFactorSetup").GetBoolean());
    }

    [Fact]
    public async Task AppSetup_WithWrongPasswordOrWrongCode_DoesNotEnable()
    {
        var user = await CreateUserAsync();
        Assert.Equal(400, Status(await Settings(user.Id).StartApp(new PasswordConfirmRequest("falsch"))));
        Body(await Settings(user.Id).StartApp(new PasswordConfirmRequest(Password)));
        Assert.Equal(400, Status(await Settings(user.Id).ConfirmApp(new CodeRequest("000000"))));
        Assert.False((await Users.FindByIdAsync(user.Id.ToString()))!.TwoFactorEnabled);
    }

    [Fact]
    public async Task AppLogin_NeedsCode_AndRejectsReplayedCode()
    {
        var user = await CreateUserAsync();
        var (secret, _) = await EnableAppAsync(user.Id);
        _time.Now = _time.Now.AddMinutes(2);

        var first = await LoginAsync();
        Assert.True(first.GetProperty("twoFactorRequired").GetBoolean());
        Assert.False(first.TryGetProperty("token", out _));
        Assert.Equal("app", first.GetProperty("method").GetString());
        var challenge = first.GetProperty("challenge").GetString();

        var wrong = await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, "000000"), CancellationToken.None);
        Assert.Equal("wrongCode", Body(wrong).GetProperty("code").GetString());

        var code = CurrentCode(secret, _time.Now);
        var ok = Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, code), CancellationToken.None));
        Assert.False(string.IsNullOrEmpty(ok.GetProperty("token").GetString()));

        // Dieselbe Kennung ist verbraucht, und derselbe Code gilt auch bei einer neuen Anmeldung nicht noch einmal.
        Assert.Equal("expired", Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, code), CancellationToken.None)).GetProperty("code").GetString());
        var second = (await LoginAsync()).GetProperty("challenge").GetString();
        Assert.Equal("wrongCode", Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(second, code), CancellationToken.None)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task RecoveryCode_WorksOnce_AndSendsNotice()
    {
        var user = await CreateUserAsync();
        var (_, codes) = await EnableAppAsync(user.Id);

        var challenge = (await LoginAsync()).GetProperty("challenge").GetString();
        var ok = Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, codes[0].ToUpperInvariant()), CancellationToken.None));
        Assert.Equal(TwoFactorService.RecoveryCodeCount - 1, ok.GetProperty("recoveryCodesLeft").GetInt32());
        Assert.Contains(_sent, m => m.Html.Contains("Wiederherstellungscode verwendet"));

        var again = (await LoginAsync()).GetProperty("challenge").GetString();
        Assert.Equal("wrongCode", Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(again, codes[0]), CancellationToken.None)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task RememberedDevice_SkipsCodeFor30Days_UntilForgotten()
    {
        var user = await CreateUserAsync();
        var (secret, _) = await EnableAppAsync(user.Id);
        _time.Now = _time.Now.AddMinutes(1);

        var challenge = (await LoginAsync()).GetProperty("challenge").GetString();
        var ok = Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, CurrentCode(secret, _time.Now), RememberDevice: true),
            CancellationToken.None));
        var device = ok.GetProperty("deviceToken").GetString();
        Assert.False(string.IsNullOrEmpty(device));

        Assert.True((await LoginAsync(deviceToken: device)).TryGetProperty("token", out _));
        // Fremdes Gerätetoken eines anderen Kontos hilft nicht.
        await CreateUserAsync("bert@example.org");
        await EnableAppAsync((await Users.FindByEmailAsync("bert@example.org"))!.Id);
        Assert.True((await LoginAsync("bert@example.org", device)).GetProperty("twoFactorRequired").GetBoolean());

        _time.Now = _time.Now.AddDays(31);
        Assert.True((await LoginAsync(deviceToken: device)).GetProperty("twoFactorRequired").GetBoolean());

        _time.Now = _time.Now.AddDays(-30);
        Assert.Equal(204, Status(await Settings(user.Id).ForgetDevices(CancellationToken.None)));
        Assert.True((await LoginAsync(deviceToken: device)).GetProperty("twoFactorRequired").GetBoolean());
    }

    [Fact]
    public async Task EmailMethod_SendsCodePerLogin_AndResendIsThrottled()
    {
        var user = await CreateUserAsync();
        Body(await Settings(user.Id).StartEmail(new PasswordConfirmRequest(Password)));
        var setupCode = Regex.Match(_sent[^1].Html, @">(\d{6})<").Groups[1].Value;
        Assert.Equal(200, Status(await Settings(user.Id).ConfirmEmail(new CodeRequest(setupCode))));
        Assert.Equal("email", (await Users.FindByIdAsync(user.Id.ToString()))!.TwoFactorMethod);

        _sent.Clear();
        var login = await LoginAsync();
        Assert.Equal("email", login.GetProperty("method").GetString());
        Assert.Equal("a***@example.org", login.GetProperty("email").GetString());
        var challenge = login.GetProperty("challenge").GetString();
        var mailCode = Regex.Match(_sent.Single().Subject, @"(\d{6})").Groups[1].Value;

        // Sofort erneut schicken geht nicht (30 Sekunden), danach schon — und dann gilt nur noch der neue Code.
        Assert.Equal(400, Status(await Auth().ResendTwoFactorCode(new TwoFactorResendRequest(challenge))));
        _time.Now = _time.Now.AddSeconds(31);
        Assert.Equal(204, Status(await Auth().ResendTwoFactorCode(new TwoFactorResendRequest(challenge))));
        var newCode = Regex.Match(_sent[^1].Subject, @"(\d{6})").Groups[1].Value;
        if (newCode != mailCode)
            Assert.Equal("wrongCode", Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, mailCode), CancellationToken.None)).GetProperty("code").GetString());
        var ok = Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, newCode), CancellationToken.None));
        Assert.False(string.IsNullOrEmpty(ok.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task FiveWrongCodes_LockTheAccount_EvenAcrossLogins()
    {
        var user = await CreateUserAsync();
        var (secret, _) = await EnableAppAsync(user.Id);

        // Zwischendurch neu mit richtigem Passwort anmelden setzt den Zähler nicht zurück.
        for (var i = 0; i < 4; i++)
        {
            var c = (await LoginAsync()).GetProperty("challenge").GetString();
            Assert.Equal("wrongCode", Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(c, "000000"), CancellationToken.None)).GetProperty("code").GetString());
        }
        var last = (await LoginAsync()).GetProperty("challenge").GetString();
        Assert.Equal("lockedOut", Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(last, "000000"), CancellationToken.None)).GetProperty("code").GetString());

        // Gesperrt: auch mit richtigem Passwort keine Anmeldung.
        Assert.Equal(401, Status(await Auth().Login(new LoginRequest("anna@example.org", Password), CancellationToken.None)));
        Assert.True(await Users.IsLockedOutAsync((await Users.FindByIdAsync(user.Id.ToString()))!));
        _ = secret;
    }

    [Fact]
    public async Task RequiredRole_TokenCarriesSetupClaim_AndDisableIsRefused()
    {
        var user = await CreateUserAsync(role: "Admin");
        var db = _services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();
        db.SiteSettings.Add(new SiteSettings { TwoFactorRequiredRolesJson = "[\"Admin\"]" });
        await db.SaveChangesAsync();

        var login = await LoginAsync();
        Assert.True(login.GetProperty("requiresTwoFactorSetup").GetBoolean());
        var claims = new JwtSecurityTokenHandler().ReadJwtToken(login.GetProperty("token").GetString()).Claims;
        Assert.Contains(claims, c => c.Type == TwoFactorSetupEnforcementMiddleware.ClaimType && c.Value == "1");

        var (secret, _) = await EnableAppAsync(user.Id);
        _time.Now = _time.Now.AddMinutes(1);
        var challenge = (await LoginAsync()).GetProperty("challenge").GetString();
        var ok = Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, CurrentCode(secret, _time.Now)), CancellationToken.None));
        Assert.False(ok.GetProperty("requiresTwoFactorSetup").GetBoolean());
        Assert.DoesNotContain(new JwtSecurityTokenHandler().ReadJwtToken(ok.GetProperty("token").GetString()).Claims,
            c => c.Type == TwoFactorSetupEnforcementMiddleware.ClaimType);

        Assert.Equal(409, Status(await Settings(user.Id).Disable(new PasswordConfirmRequest(Password), CancellationToken.None)));
    }

    [Fact]
    public async Task Disable_RemovesSecretsAndDevices_PasswordIsEnoughAgain()
    {
        var user = await CreateUserAsync();
        var (secret, _) = await EnableAppAsync(user.Id);
        _time.Now = _time.Now.AddMinutes(1);
        var challenge = (await LoginAsync()).GetProperty("challenge").GetString();
        Body(await Auth().LoginTwoFactor(new TwoFactorLoginRequest(challenge, CurrentCode(secret, _time.Now), RememberDevice: true), CancellationToken.None));

        Assert.Equal(400, Status(await Settings(user.Id).Disable(new PasswordConfirmRequest("falsch"), CancellationToken.None)));
        Assert.Equal(200, Status(await Settings(user.Id).Disable(new PasswordConfirmRequest(Password), CancellationToken.None)));

        var reloaded = (await Users.FindByIdAsync(user.Id.ToString()))!;
        Assert.False(reloaded.TwoFactorEnabled);
        Assert.Null(reloaded.TwoFactorMethod);
        Assert.Null(await Users.GetAuthenticationTokenAsync(reloaded, "LarpArt2FA", "AuthenticatorKey"));
        Assert.Equal(0, await _services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>().TrustedDevices.CountAsync());
        Assert.True((await LoginAsync()).TryGetProperty("token", out _));
    }

    [Fact]
    public async Task StoredSecrets_AreNotPlainText()
    {
        var user = await CreateUserAsync();
        var (secret, codes) = await EnableAppAsync(user.Id);
        var reloaded = (await Users.FindByIdAsync(user.Id.ToString()))!;
        var key = await Users.GetAuthenticationTokenAsync(reloaded, "LarpArt2FA", "AuthenticatorKey");
        var recovery = await Users.GetAuthenticationTokenAsync(reloaded, "LarpArt2FA", "RecoveryCodes");
        Assert.DoesNotContain(Base32.Encode(secret), key);
        Assert.DoesNotContain(codes[0].Replace("-", ""), recovery);
        Assert.DoesNotContain(codes[0], recovery);
    }
}
