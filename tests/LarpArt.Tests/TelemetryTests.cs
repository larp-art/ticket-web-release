using Xunit;
using System.Net;
using System.Text.Json.Nodes;
using LarpArt.Api.Plugins;
using LarpArt.Api.Telemetry;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LarpArt.Tests;

public sealed class TelemetryTests
{
    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpStatusCode> respond) : HttpMessageHandler
    {
        public List<(string Url, string? Auth, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.Parameter, body));
            return new HttpResponseMessage(respond(request));
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private readonly Clock _clock = new(new DateTimeOffset(2026, 11, 28, 10, 15, 0, TimeSpan.Zero));
    private readonly TelemetryRecorder _recorder;
    private readonly ServiceProvider _sp;

    public TelemetryTests()
    {
        _recorder = new TelemetryRecorder(_clock);
        var interceptor = new TelemetrySaveChangesInterceptor(_recorder);
        var dbName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName).AddInterceptors(interceptor));
        _sp = services.BuildServiceProvider();
    }

    private AppDbContext Db() => _sp.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    private long Count(string key) =>
        _recorder.Drain().Where(kv => kv.Key.Key == key).Sum(kv => kv.Value.Count);

    private static Registration NewRegistration(DateTime created) => new()
    {
        Id = Guid.NewGuid(),
        EventId = Guid.NewGuid(),
        FirstName = "A",
        LastName = "B",
        Email = "a@example.org",
        CryptCode = "X",
        CreatedAt = created,
    };

    [Fact]
    public async Task Interceptor_CountsRegistrationKinds()
    {
        var db = Db();
        db.Registrations.Add(NewRegistration(DateTime.UtcNow));
        var door = NewRegistration(DateTime.UtcNow);
        door.ConfirmedAt = DateTime.UtcNow;
        db.Registrations.Add(door);
        // Neuanmeldung aus dem Web-Check-in: noch nicht bestätigt, aber als "an der Tür" gekennzeichnet
        var webDoor = NewRegistration(DateTime.UtcNow);
        webDoor.CreatedAtDoor = true;
        db.Registrations.Add(webDoor);
        var transfer = NewRegistration(DateTime.UtcNow);
        transfer.TransferredFromId = Guid.NewGuid();
        db.Registrations.Add(transfer);
        await db.SaveChangesAsync();

        var drained = _recorder.Drain();
        Assert.Equal(1, drained.Single(kv => kv.Key.Key == TelemetryKeys.Anmeldung).Value.Count);
        Assert.Equal(2, drained.Single(kv => kv.Key.Key == TelemetryKeys.AnmeldungTuer).Value.Count);
        Assert.Equal(1, drained.Single(kv => kv.Key.Key == TelemetryKeys.AnmeldungUebertragung).Value.Count);
    }

    [Fact]
    public async Task Interceptor_CountsConfirmationAndPaymentWithDurations()
    {
        var created = DateTime.UtcNow.AddHours(-5);
        var reg = NewRegistration(created);
        await using (var db = Db())
        {
            db.Registrations.Add(reg);
            await db.SaveChangesAsync();
        }
        _recorder.Drain();

        await using (var db = Db())
        {
            var r = await db.Registrations.SingleAsync();
            r.UpdateStatus("Confirmed");
            await db.SaveChangesAsync();
            // Zweites Bestätigen zählt nicht erneut
            r.UpdateStatus("Confirmed");
            await db.SaveChangesAsync();
        }
        var drained = _recorder.Drain();
        Assert.Equal(1, drained.Single(kv => kv.Key.Key == TelemetryKeys.Bestaetigt).Value.Count);
        var wait = drained.Single(kv => kv.Key.Key == TelemetryKeys.DauerAnmeldungBisBestaetigung).Value;
        Assert.True(wait.IsDuration);
        Assert.InRange(wait.Sum, 5 * 3600 - 60, 5 * 3600 + 60);

        await using (var db = Db())
        {
            var r = await db.Registrations.SingleAsync();
            r.PaymentPeriodStartedAt = DateTime.UtcNow.AddDays(-2);
            r.UpdateStatus("Paid");
            await db.SaveChangesAsync();
        }
        drained = _recorder.Drain();
        Assert.Equal(1, drained.Single(kv => kv.Key.Key == TelemetryKeys.Bezahlt).Value.Count);
        Assert.InRange(drained.Single(kv => kv.Key.Key == TelemetryKeys.DauerZahlungsaufforderungBisBezahlt).Value.Sum,
            2 * 86400 - 60, 2 * 86400 + 60);
    }

    [Fact]
    public async Task Interceptor_CountsApplicationsAndDecisions()
    {
        var reg = NewRegistration(DateTime.UtcNow.AddDays(-3));
        reg.ConfirmedAt = DateTime.UtcNow.AddDays(-1);
        reg.Status = "Confirmed";
        await using (var db = Db())
        {
            db.Registrations.Add(reg);
            await db.SaveChangesAsync();
        }
        _recorder.Drain();

        await using (var db = Db())
        {
            db.CharacterApplications.Add(new CharacterApplication { Id = Guid.NewGuid(), RegistrationId = reg.Id, Email = "a@example.org", CreatedAt = DateTime.UtcNow });
            db.CharacterApplications.Add(new CharacterApplication { Id = Guid.NewGuid(), Email = "b@example.org", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var drained = _recorder.Drain();
        Assert.Equal(2, drained.Single(kv => kv.Key.Key == TelemetryKeys.Bewerbung).Value.Count);
        var gap = drained.Single(kv => kv.Key.Key == TelemetryKeys.DauerBestaetigungBisBewerbung).Value;
        Assert.Equal(1, gap.Count);
        Assert.InRange(gap.Sum, 86400 - 60, 86400 + 60);

        await using (var db = Db())
        {
            var apps = await db.CharacterApplications.ToListAsync();
            apps[0].Accept();
            apps[1].Reject();
            await db.SaveChangesAsync();
        }
        drained = _recorder.Drain();
        Assert.Equal(1, drained.Single(kv => kv.Key.Key == TelemetryKeys.BewerbungAngenommen).Value.Count);
        Assert.Equal(1, drained.Single(kv => kv.Key.Key == TelemetryKeys.BewerbungAbgelehnt).Value.Count);
    }

    [Fact]
    public async Task Interceptor_CountsRejectionAndNewAccounts()
    {
        await using (var db = Db())
        {
            db.CharacterApplications.Add(new CharacterApplication { Id = Guid.NewGuid(), Email = "a@example.org" });
            db.Users.Add(new ApplicationUser { Id = Guid.NewGuid(), UserName = "u@example.org", Email = "u@example.org" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(1, Count(TelemetryKeys.KontoNeu));

        await using (var db = Db())
        {
            (await db.CharacterApplications.SingleAsync()).Reject();
            await db.SaveChangesAsync();
        }
        Assert.Equal(1, Count(TelemetryKeys.BewerbungAbgelehnt));
    }

    [Fact]
    public void Recorder_RestoreKeepsDurations()
    {
        _recorder.Duration("dauer.x", TimeSpan.FromSeconds(10));
        _recorder.Duration("dauer.x", TimeSpan.FromSeconds(30));
        _recorder.Duration("dauer.x", TimeSpan.FromSeconds(-5));
        var drained = _recorder.Drain();
        _recorder.Restore(drained);
        _recorder.Duration("dauer.x", TimeSpan.FromSeconds(20));
        var b = _recorder.Drain().Single().Value;
        Assert.Equal(3, b.Count);
        Assert.Equal(60, b.Sum);
        Assert.Equal(10, b.Min);
        Assert.Equal(30, b.Max);
    }

    private (TelemetryService Service, FakeHandler Http) Service(Func<HttpRequestMessage, HttpStatusCode> respond, string? token = "signed.token.value")
    {
        var handler = new FakeHandler(respond);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Licensing:Key"] = "LIC-KEY-1234567890",
            ["Licensing:Domain"] = "example.org",
            ["Licensing:BaseUrl"] = "https://lizenz.test",
            ["Telemetry:Url"] = "https://ziel.test",
        }).Build();
        if (token != null)
        {
            using var db = Db();
            db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), LicenseSnapshotJson = $$"""{"PublicKeyPem":null,"SignedToken":"{{token}}","Reason":null}""" });
            db.SaveChanges();
        }
        var service = new TelemetryService(_sp.GetRequiredService<IServiceScopeFactory>(), _recorder, new Factory(handler), config,
            new List<LoadedPlugin>(), _clock, NullLogger<TelemetryService>.Instance);
        return (service, handler);
    }

    [Fact]
    public async Task Run_PacksCompletedHourAndSendsWithToken()
    {
        var (service, http) = Service(_ => HttpStatusCode.NoContent);
        _recorder.Count(TelemetryKeys.Anmeldung, 3);
        _recorder.Count(TelemetryKeys.Addon("Shop"), 7);
        _recorder.Duration(TelemetryKeys.DauerAnmeldungBisBestaetigung, TimeSpan.FromHours(2));
        await service.FlushAsync(default);

        // Noch in derselben Stunde: nur die Vorstunde wird (leer) gepackt
        await service.RunAsync(default);
        await using (var db = Db())
            Assert.Equal(new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc), (await db.TelemetryPackages.SingleAsync()).HourStartUtc);

        _clock.Now = _clock.Now.AddHours(1);
        await service.RunAsync(default);

        await using (var db = Db())
        {
            var packages = await db.TelemetryPackages.OrderBy(p => p.HourStartUtc).ToListAsync();
            Assert.Equal(2, packages.Count);
            Assert.All(packages, p => Assert.Equal(TelemetryPackageStatus.Sent, p.Status));
            var payload = JsonNode.Parse(packages[1].PayloadJson)!;
            Assert.Equal("2026-11-28T10:00:00Z", payload["hourStartUtc"]!.GetValue<string>());
            Assert.Equal(3, payload["counters"]!["anmeldung"]!.GetValue<long>());
            Assert.Equal(7, payload["addonUsage"]!["Shop"]!.GetValue<long>());
            Assert.Equal(7200, payload["durations"]!["anmeldung_bis_bestaetigung"]!["sumSeconds"]!.GetValue<double>());
            Assert.Equal("example.org", payload["domain"]!.GetValue<string>());
            Assert.Empty(await db.TelemetryCounters.ToListAsync());
        }
        Assert.All(http.Requests, r =>
        {
            Assert.Equal("https://ziel.test/api/instance-manager/telemetry", r.Url);
            Assert.Equal("signed.token.value", r.Auth);
            Assert.DoesNotContain("LIC-KEY", r.Body);
        });
    }

    [Fact]
    public async Task RunNow_CutsCurrentPeriod_AndHourPackageCoversOnlyTheRest()
    {
        var (service, _) = Service(_ => HttpStatusCode.NoContent);
        await service.RunAsync(default); // Vorstunde 09:00, Ausgangslage

        // 10:15: zwei Anmeldungen, dann „Jetzt senden“
        _recorder.Count(TelemetryKeys.Anmeldung, 2);
        await service.RunAsync(default, cutNow: true);

        // 10:40: eine weitere, nach der vollen Stunde automatisch
        _clock.Now = _clock.Now.AddMinutes(25);
        _recorder.Count(TelemetryKeys.Anmeldung);
        await service.FlushAsync(default);
        _clock.Now = _clock.Now.AddMinutes(21); // 11:01
        await service.RunAsync(default);

        await using var db = Db();
        var packages = await db.TelemetryPackages.OrderBy(p => p.PeriodStartUtc).ToListAsync();
        var at = (int h, int m) => new DateTime(2026, 11, 28, h, m, 0, DateTimeKind.Utc);
        Assert.Equal([(at(9, 0), at(10, 0)), (at(10, 0), at(10, 15)), (at(10, 15), at(11, 0))],
            packages.Select(p => (p.PeriodStartUtc, p.PeriodEndUtc)).ToList());
        Assert.All(packages.Skip(1), p => Assert.Equal(at(10, 0), p.HourStartUtc));
        Assert.All(packages, p => Assert.Equal(TelemetryPackageStatus.Sent, p.Status));

        var cut = JsonNode.Parse(packages[1].PayloadJson)!;
        Assert.Equal("2026-11-28T10:00:00Z", cut["hourStartUtc"]!.GetValue<string>());
        Assert.Equal("2026-11-28T10:15:00Z", cut["periodEndUtc"]!.GetValue<string>());
        Assert.Equal(2, cut["counters"]!["anmeldung"]!.GetValue<long>());
        var rest = JsonNode.Parse(packages[2].PayloadJson)!;
        Assert.Equal("2026-11-28T10:15:00Z", rest["periodStartUtc"]!.GetValue<string>());
        Assert.Equal(1, rest["counters"]!["anmeldung"]!.GetValue<long>());
        Assert.Empty(await db.TelemetryCounters.ToListAsync());
    }

    [Fact]
    public async Task Run_WithoutToken_KeepsPendingAndSendsNothing()
    {
        var (service, http) = Service(_ => HttpStatusCode.NoContent, token: null);
        await service.RunAsync(default);
        Assert.Empty(http.Requests);
        await using var db = Db();
        var p = await db.TelemetryPackages.SingleAsync();
        Assert.Equal(TelemetryPackageStatus.Pending, p.Status);
        Assert.Contains("keine Lizenz", p.LastError);
    }

    [Fact]
    public async Task Run_Failure_ReportsToLicenseServerOncePerHour_AndCatchesUpLater()
    {
        var down = true;
        var (service, http) = Service(r => r.RequestUri!.Host == "ziel.test" && down ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        await service.RunAsync(default);
        _clock.Now = _clock.Now.AddMinutes(15);
        await service.RunAsync(default);

        var reports = http.Requests.Where(r => r.Url == "https://lizenz.test/api/telemetry-failure").ToList();
        Assert.Single(reports);
        var body = JsonNode.Parse(reports[0].Body)!;
        Assert.Equal("LIC-KEY-1234567890", body["licenseKey"]!.GetValue<string>());
        Assert.Equal(1, body["pendingPackages"]!.GetValue<int>());

        _clock.Now = _clock.Now.AddHours(2);
        down = false;
        await service.RunAsync(default);
        await using var db = Db();
        var packages = await db.TelemetryPackages.ToListAsync();
        Assert.Equal(3, packages.Count);
        Assert.All(packages, p => Assert.Equal(TelemetryPackageStatus.Sent, p.Status));
    }

    [Fact]
    public void TokenFromSnapshot_ReadsSignedToken()
    {
        Assert.Equal("abc", TelemetryService.TokenFromSnapshot("""{"SignedToken":"abc"}"""));
        Assert.Null(TelemetryService.TokenFromSnapshot("kaputt"));
        Assert.Null(TelemetryService.TokenFromSnapshot(null));
    }
}
