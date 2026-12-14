using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Plugins;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.PluginContracts.Licensing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Lizenzschlüssel im Admin-Bereich: Vorrang vor der Secret-Datei, sofort geprüft, nur maskiert angezeigt; Neustart-Knopf.</summary>
public class LicenseKeySettingsTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly List<string> sentKeys = [];

    private (LicensingController controller, IConfiguration config) Controller(string? secretKey)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Licensing:Key"] = secretKey,
            ["Licensing:Domain"] = "testsystem.larp-art.eu",
            ["Licensing:BaseUrls"] = "https://lizenz.example",
        }).Build();
        // Lizenzserver-Attrappe: kennt keinen Schlüssel (Urteil ohne Token) und merkt sich, welcher Schlüssel ankam
        var handler = new StubHandler(async req =>
        {
            var body = await req.Content!.ReadFromJsonAsync<JsonElement>();
            sentKeys.Add(body.GetProperty("licenseKey").GetString()!);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { valid = false, reason = "not_found" }) };
        });
        var guard = new LicenseGuard(new StubFactory(handler), new NullStore(), config, NullLogger<LicenseGuard>.Instance);
        var controller = new LicensingController(guard, guard, config, db, new LicenseKeySettings(secretKey, secretKey),
            NullLogger<LicensingController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Admin } },
        };
        return (controller, config);
    }

    private static readonly ClaimsPrincipal Admin = new(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test"));

    private static JsonElement Json(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task Entered_key_wins_over_the_secret_file_and_is_checked_at_once()
    {
        var (controller, config) = Controller("LART-SECRET-0000-1111");
        var details = Json(await controller.SetKey(new("  LART-EINGETRAGEN-2222-3333 \n"), default));

        Assert.Equal("LART-EINGETRAGEN-2222-3333", config["Licensing:Key"]);
        Assert.Equal("LART-EINGETRAGEN-2222-3333", (await db.SiteSettings.SingleAsync()).LicenseKey);
        Assert.Equal(["LART-EINGETRAGEN-2222-3333"], sentKeys);
        Assert.Equal("settings", details.GetProperty("keySource").GetString());
        Assert.Equal("notLicensed", details.GetProperty("state").GetString());
        Assert.Equal("not_found", details.GetProperty("reason").GetString());
        Assert.True(details.GetProperty("restartRecommended").GetBoolean());
        // Der Schlüssel selbst geht nie zurück an den Browser
        Assert.DoesNotContain("EINGETRAGEN", details.GetRawText());
        Assert.Equal("LART-…3333", details.GetProperty("keyHint").GetString());
    }

    [Fact]
    public async Task Removing_the_entered_key_falls_back_to_the_secret_file()
    {
        db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), LicenseKey = "LART-ALT-4444-5555" });
        await db.SaveChangesAsync();
        var (controller, config) = Controller("LART-SECRET-0000-1111");

        var details = Json(await controller.SetKey(new(""), default));

        Assert.Null((await db.SiteSettings.SingleAsync()).LicenseKey);
        Assert.Equal("LART-SECRET-0000-1111", config["Licensing:Key"]);
        Assert.Equal("secret", details.GetProperty("keySource").GetString());
        Assert.False(details.GetProperty("restartRecommended").GetBoolean());
    }

    [Fact]
    public async Task Without_any_key_the_instance_is_not_licensed()
    {
        var (controller, _) = Controller(null);
        var details = Json(await controller.SetKey(new(null), default));
        Assert.Equal("none", details.GetProperty("keySource").GetString());
        Assert.False(details.GetProperty("keyConfigured").GetBoolean());
        Assert.Equal("notLicensed", details.GetProperty("state").GetString());
        Assert.Empty(sentKeys);
    }

    [Theory]
    [InlineData("LART-MIT LEERZEICHEN")]
    [InlineData("LART-\u0007")]
    public async Task Malformed_key_is_rejected(string key)
    {
        var (controller, _) = Controller(null);
        Assert.IsType<BadRequestObjectResult>(await controller.SetKey(new(key), default));
        Assert.Empty(db.SiteSettings);
    }

    [Fact]
    public async Task Too_long_key_is_rejected()
    {
        var (controller, _) = Controller(null);
        Assert.IsType<BadRequestObjectResult>(await controller.SetKey(new(new string('A', LicenseKeySettings.MaxLength + 1)), default));
    }

    [Fact]
    public async Task Restart_stops_the_application_after_the_answer()
    {
        var lifetime = new FakeLifetime();
        var controller = new SystemController(new SystemRestarter(lifetime, NullLogger<SystemRestarter>.Instance))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Admin } },
        };
        Assert.IsType<AcceptedResult>(controller.Restart());
        Assert.False(lifetime.Stopped.Task.IsCompleted);   // erst die Antwort, dann beenden
        Assert.Same(lifetime.Stopped.Task, await Task.WhenAny(lifetime.Stopped.Task, Task.Delay(5000)));
    }

    [Fact]
    public void Key_hint_never_shows_the_whole_key()
    {
        Assert.Equal("LART-…WXYZ", LicenseKeySettings.Mask("LART-ABCD-EFGH-WXYZ"));
        Assert.Equal("••••", LicenseKeySettings.Mask("kurz"));
        Assert.Null(LicenseKeySettings.Mask("  "));
    }

    // --- Start-Wettlauf: Datenbank noch nicht erreichbar, wenn der Schlüssel gelesen wird ---

    [Fact]
    public async Task Start_waits_for_a_database_that_comes_up_late()
    {
        var calls = 0;
        var key = await LicenseKeySettings.LoadWithRetryAsync(_ =>
        {
            if (++calls < 3) throw new Npgsql.NpgsqlException("Connection refused");
            return Task.FromResult<string?>(" LART-ABCD-EFGH \n");
        }, NullLogger.Instance, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10));
        Assert.Equal("LART-ABCD-EFGH", key);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task Start_does_not_wait_when_the_database_answers_without_the_column()
    {
        var calls = 0;
        var started = DateTime.UtcNow;
        var key = await LicenseKeySettings.LoadWithRetryAsync(_ =>
        {
            calls++;
            throw new Npgsql.PostgresException("column \"LicenseKey\" does not exist", "ERROR", "ERROR", "42703");
        }, NullLogger.Instance, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1));
        Assert.Null(key);
        Assert.Equal(1, calls);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Start_gives_up_after_the_wait_and_runs_without_entered_key()
    {
        var calls = 0;
        var key = await LicenseKeySettings.LoadWithRetryAsync(_ => { calls++; throw new TimeoutException(); },
            NullLogger.Instance, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(20));
        Assert.Null(key);
        Assert.InRange(calls, 2, 10);
    }

    [Fact]
    public void Key_missed_at_start_is_taken_after_the_migration_only_if_it_was_missing()
    {
        Assert.Equal("LART-SPAET", LicenseKeySettings.KeyMissedAtStart(null, " LART-SPAET "));
        Assert.Null(LicenseKeySettings.KeyMissedAtStart("LART-FRUEH", "LART-SPAET"));   // beim Start gelesen: bleibt
        Assert.Null(LicenseKeySettings.KeyMissedAtStart(null, null));                    // keiner eingetragen
        Assert.Null(LicenseKeySettings.KeyMissedAtStart(null, "  "));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => respond(request);
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class NullStore : ILicenseSnapshotStore
    {
        public Task<string?> LoadAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => Stopped.TrySetResult();
    }
}
