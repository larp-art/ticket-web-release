using System.Net;
using System.Text;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Plugins;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using LarpArt.PluginContracts.Licensing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Online-Zahlung über Stripe: Signatur des Webhooks, Einstellungen, Bezahlseite, Verbuchen (genau einmal), Weiterreichen an Addons.
// Stripe selbst wird nie aufgerufen: Alle Anfragen landen in FakeStripe.
public class StripeTests
{
    // Zusammengesetzt, damit die Beispielwerte im Quelltext nicht wie echte Schlüssel aussehen (Geheimnis-Scanner)
    const string Key = "sk_" + "test_" + "51Beispiel0000000000000000abcd";
    const string LiveKey = "sk_" + "live_" + "51Beispiel0000000000000000wxyz";
    const string WebhookSecret = "whsec_" + "Beispielgeheimnis0000000000";
    const string SessionId = "cs_test_a1B2c3D4e5F6";
    const string PaymentIntent = "pi_3Beispiel";

    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // ── Signatur ─────────────────────────────────────────────────────────────

    static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    static readonly byte[] Payload = Encoding.UTF8.GetBytes("{\"id\":\"evt_1\",\"type\":\"checkout.session.completed\"}");

    static string Header(string secret = WebhookSecret, DateTimeOffset? at = null, byte[]? payload = null) =>
        StripeSignature.HeaderFor(payload ?? Payload, secret, (at ?? Now).ToUnixTimeSeconds());

    [Fact]
    public void Signature_valid_within_tolerance()
    {
        Assert.True(StripeSignature.IsValid(Payload, Header(), WebhookSecret, Now));
        Assert.True(StripeSignature.IsValid(Payload, Header(at: Now.AddMinutes(-4)), WebhookSecret, Now));
        // Leerzeichen um die Teile stören nicht
        Assert.True(StripeSignature.IsValid(Payload, Header().Replace(",", " , "), WebhookSecret, Now));
    }

    [Fact]
    public void Signature_with_wrong_secret_or_changed_payload_is_rejected()
    {
        Assert.False(StripeSignature.IsValid(Payload, Header("whsec_anderes"), WebhookSecret, Now));
        Assert.False(StripeSignature.IsValid(Encoding.UTF8.GetBytes("{\"id\":\"evt_2\"}"), Header(), WebhookSecret, Now));
        Assert.False(StripeSignature.IsValid(Payload, Header(), "", Now));
        Assert.False(StripeSignature.IsValid(Payload, Header(), null, Now));
    }

    [Fact]
    public void Signature_with_stale_or_future_timestamp_is_rejected()
    {
        Assert.False(StripeSignature.IsValid(Payload, Header(at: Now.AddMinutes(-6)), WebhookSecret, Now));
        Assert.False(StripeSignature.IsValid(Payload, Header(at: Now.AddMinutes(6)), WebhookSecret, Now));
        // Zeitstempel nachträglich aufgefrischt: Er ist mitsigniert
        var old = Now.AddHours(-2).ToUnixTimeSeconds();
        var refreshed = Header(at: Now.AddHours(-2)).Replace($"t={old}", $"t={Now.ToUnixTimeSeconds()}");
        Assert.False(StripeSignature.IsValid(Payload, refreshed, WebhookSecret, Now));
    }

    [Fact]
    public void Signature_accepts_any_of_several_v1()
    {
        var good = Header().Split("v1=")[1];
        var t = Now.ToUnixTimeSeconds();
        var other = Header("whsec_altes").Split("v1=")[1];
        Assert.True(StripeSignature.IsValid(Payload, $"t={t},v1={other},v1={good}", WebhookSecret, Now));
        Assert.True(StripeSignature.IsValid(Payload, $"t={t},v1={good},v1={other},v0=abc", WebhookSecret, Now));
        Assert.True(StripeSignature.IsValid(Payload, $"t={t},v1=keinhex,v1={good}", WebhookSecret, Now));
        Assert.False(StripeSignature.IsValid(Payload, $"t={t},v1={other},v1={other}", WebhookSecret, Now));
        // v0 allein zählt nicht, auch wenn der Wert stimmt
        Assert.False(StripeSignature.IsValid(Payload, $"t={t},v0={good}", WebhookSecret, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("kaputt")]
    [InlineData("t=,v1=")]
    [InlineData("t=abc,v1=00")]
    [InlineData("t=-5,v1=00")]
    [InlineData("t=99999999999999999999,v1=00")]
    [InlineData("t=1797336000")]
    [InlineData("v1=00ff")]
    [InlineData("t=1797336000,v1=zz")]
    [InlineData("t=1797336000,v1")]
    [InlineData("=,=,=")]
    public void Signature_with_broken_header_is_rejected(string? header) =>
        Assert.False(StripeSignature.IsValid(Payload, header, WebhookSecret, DateTimeOffset.FromUnixTimeSeconds(1797336000)));

    // ── Aufbau ───────────────────────────────────────────────────────────────

    sealed record Call(HttpMethod Method, string PathAndQuery, string? Authorization, string? IdempotencyKey, string? Version, Dictionary<string, string> Form);

    sealed class FakeStripe : HttpMessageHandler
    {
        public List<Call> Calls { get; } = [];
        public Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> Respond { get; set; } =
            _ => (HttpStatusCode.NotFound, """{"error":{"message":"No such thing","type":"invalid_request_error","code":"resource_missing"}}""");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("api.stripe.com", request.RequestUri!.Host);
            var form = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            var fields = form.Length == 0 ? [] : form.Split('&').Select(p => p.Split('=', 2))
                .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));
            lock (Calls)
                Calls.Add(new Call(request.Method, request.RequestUri.PathAndQuery, request.Headers.Authorization?.ToString(),
                    request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null,
                    request.Headers.TryGetValues("Stripe-Version", out var versions) ? versions.Single() : null, fields));
            var (status, body) = Respond(request);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    static AppDbContext Memory() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    // Veranstaltung "testcon" mit Online-Zahlung, Ticket zu 80 €, davon 30 € bezahlt: 50 € offen
    static async Task<Registration> SeedAsync(AppDbContext db, bool allowStripe = true, string status = "PartialPayment", decimal? paid = 30,
        bool requested = true, string name = "anna")
    {
        if (!await db.SiteSettings.AnyAsync())
            db.SiteSettings.Add(new SiteSettings { Id = Guid.NewGuid(), SiteUrl = "https://tickets.example" });
        var ev = await db.Events.Include(e => e.ParticipantCategories).FirstOrDefaultAsync();
        if (ev == null)
        {
            ev = new Event
            {
                Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true, AllowStripe = allowStripe,
                StartDate = DateTime.UtcNow.AddDays(60), EndDate = DateTime.UtcNow.AddDays(62),
            };
            ev.ParticipantCategories.Add(new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 80 });
            db.Events.Add(ev);
        }
        var reg = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = name, LastName = "Test", Email = $"{name}@example.com", CryptCode = name.ToUpper() + "7QX",
            ParticipantCategoryId = ev.ParticipantCategories.First().Id, Status = status, PaidAmount = paid, TicketNumber = 12,
            CreatedAt = DateTime.UtcNow.AddDays(-10), BirthDate = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            PaymentPeriodStartedAt = requested ? DateTime.UtcNow.AddDays(-5) : null,
        };
        db.Registrations.Add(reg);
        await db.SaveChangesAsync();
        return reg;
    }

    sealed class Setup
    {
        public AppDbContext Db { get; }
        public ConfigurationManager Configuration { get; } = new();
        public IDataProtectionProvider Protection { get; }
        public FakeStripe Stripe { get; } = new();
        public IEmailOutboxService Outbox { get; } = Substitute.For<IEmailOutboxService>();
        public StripeConfig Config { get; }
        public StripeClient Client { get; }
        public StripePayments Payments { get; }

        public Setup(AppDbContext db, IDataProtectionProvider? protection = null, Dictionary<string, string?>? initial = null,
            ILicenseStatus? license = null)
        {
            Db = db;
            Protection = protection ?? new EphemeralDataProtectionProvider();
            if (initial != null) Configuration.AddInMemoryCollection(initial);
            Config = new StripeConfig(Configuration, Protection, NullLogger<StripeConfig>.Instance, license ?? License(StripeConfig.LicenseKey));
            var factory = Substitute.For<IHttpClientFactory>();
            factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(Stripe, disposeHandler: false));
            Client = new StripeClient(factory, Configuration);

            var templates = Substitute.For<IEmailTemplateService>();
            templates.StatusChange(default!, default!, default!, default!, default, default!, default, default, default)
                .ReturnsForAnyArgs(new EmailContent("Betreff", "<p/>"));
            var emailConfig = Substitute.For<IEmailConfigService>();
            emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(true, false));
            Payments = new StripePayments(new RegistrationPayments(db, new RegistrationMailer(db, Configuration, Outbox, templates, emailConfig)),
                NullLogger<StripePayments>.Instance);
        }

        public StripeSettingsController Settings => new(Db, Configuration, Protection, Config, Client, NullLogger<StripeSettingsController>.Instance);

        public TicketPortalController Portal => new(Db, Configuration, Substitute.For<IEmailService>(), Outbox,
            Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(), new PaymentRecipientService(Db));

        public async Task EnableAsync(bool webhook = true, string key = Key) =>
            Assert.IsType<OkObjectResult>(await Settings.Update(new StripeSettingsRequest(true, key, webhook ? WebhookSecret : null), default));

        public int Mails => Outbox.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IEmailOutboxService.QueueAsync));

        public Task<IActionResult> CheckoutAsync(Registration reg) => Portal.StartStripeCheckout(
            new PaymentDataRequestBody(reg.Email, reg.CryptCode), Config, Client, NullLogger<TicketPortalController>.Instance, default);

        public Task<IActionResult> ConfirmAsync(Registration reg, string sessionId = SessionId) => Portal.ConfirmStripeCheckout(
            new StripeConfirmRequest(reg.Email, reg.CryptCode, sessionId), Config, Client, Payments, NullLogger<TicketPortalController>.Instance, default);

        public async Task<JsonElement?> MyBookingStripeAsync(Registration reg)
        {
            var result = Assert.IsType<OkObjectResult>(await Portal.GetMyBooking(reg.Email, reg.CryptCode, default, Config));
            var stripe = JsonSerializer.SerializeToElement(result.Value, Web).GetProperty("stripe");
            return stripe.ValueKind == JsonValueKind.Null ? null : stripe;
        }

        public StripeWebhookController Webhook(string body, string? header = null, params Func<string, JsonElement, CancellationToken, Task>[] handlers)
        {
            var services = new ServiceCollection();
            foreach (var handler in handlers)
                services.AddKeyedSingleton<Func<string, JsonElement, CancellationToken, Task>>(PluginStripeEvents.ServiceKey, (_, _) => handler);
            var bytes = Encoding.UTF8.GetBytes(body);
            var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
            http.Request.Method = "POST";
            http.Request.Body = new MemoryStream(bytes);
            http.Request.Headers[StripeSignature.Header] = header ?? StripeSignature.HeaderFor(bytes, WebhookSecret, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return new StripeWebhookController(Config, Payments, NullLogger<StripeWebhookController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = http },
            };
        }

        public async Task<int> SendAsync(string body, string? header = null, params Func<string, JsonElement, CancellationToken, Task>[] handlers) =>
            Assert.IsAssignableFrom<IStatusCodeActionResult>(await Webhook(body, header, handlers).Receive(default)).StatusCode ?? 200;

        public async Task<Registration> ReloadAsync(Registration reg)
        {
            Db.ChangeTracker.Clear();
            return await Db.Registrations.SingleAsync(r => r.Id == reg.Id);
        }
    }

    static Dictionary<string, object?> Session(Guid? registrationId, string id = SessionId, string paymentStatus = "paid", string status = "complete",
        long amount = 5000, string currency = "eur", string source = StripePayments.Source, string kind = StripePayments.KindRegistration,
        object? paymentIntent = null, string? url = null)
    {
        var metadata = new Dictionary<string, string> { ["source"] = source, ["kind"] = kind, ["event_slug"] = "testcon" };
        if (registrationId != null) metadata["registration_id"] = registrationId.Value.ToString();
        return new()
        {
            ["id"] = id, ["object"] = "checkout.session", ["status"] = status, ["payment_status"] = paymentStatus, ["amount_total"] = amount,
            ["currency"] = currency, ["payment_intent"] = paymentIntent ?? PaymentIntent, ["client_reference_id"] = registrationId?.ToString(),
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ["url"] = url, ["livemode"] = false, ["metadata"] = metadata,
        };
    }

    static string Json(object value) => JsonSerializer.Serialize(value);

    static string Event(Dictionary<string, object?> session, string type = StripePayments.EventCompleted, string id = "evt_1") =>
        Json(new Dictionary<string, object?> { ["id"] = id, ["object"] = "event", ["type"] = type, ["livemode"] = false, ["data"] = new Dictionary<string, object?> { ["object"] = session } });

    static JsonElement Body(IActionResult result) => JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value, Web);

    // ── Einstellungen ────────────────────────────────────────────────────────

    [Fact]
    public async Task Settings_never_return_secrets_and_show_hint_mode_and_webhook_address()
    {
        await using var db = Memory();
        await SeedAsync(db);
        var s = new Setup(db);

        var empty = Body(await s.Settings.Get(default));
        Assert.False(empty.GetProperty("enabled").GetBoolean());
        Assert.False(empty.GetProperty("hasSecretKey").GetBoolean());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("keyHint").ValueKind);
        Assert.Equal("https://tickets.example/api/stripe/webhook", empty.GetProperty("webhookUrl").GetString());
        Assert.Equal(StripePayments.WebhookEvents, empty.GetProperty("webhookEvents").EnumerateArray().Select(e => e.GetString()));

        var saved = await s.Settings.Update(new StripeSettingsRequest(true, $"  {Key} ", WebhookSecret), default);
        foreach (var result in new[] { saved, await s.Settings.Get(default) })
        {
            var text = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value, Web);
            Assert.DoesNotContain(Key, text);
            Assert.DoesNotContain(Key[8..^4], text);
            Assert.DoesNotContain(WebhookSecret, text);
            Assert.DoesNotContain(WebhookSecret[6..], text);
            var state = JsonDocument.Parse(text).RootElement;
            Assert.True(state.GetProperty("enabled").GetBoolean());
            Assert.True(state.GetProperty("hasSecretKey").GetBoolean());
            Assert.True(state.GetProperty("hasWebhookSecret").GetBoolean());
            Assert.False(state.GetProperty("liveMode").GetBoolean());
            Assert.Equal("sk_test_…abcd", state.GetProperty("keyHint").GetString());
        }
        // In der Datenbank nur verschlüsselt
        var stored = await db.SiteSettings.AsNoTracking().SingleAsync();
        Assert.DoesNotContain(Key, stored.StripeSecretKeyEncrypted);
        Assert.DoesNotContain(WebhookSecret, stored.StripeWebhookSecretEncrypted);
        Assert.Equal(Key, s.Config.Current.SecretKey);

        await s.Settings.Update(new StripeSettingsRequest(true, LiveKey), default);
        var live = Body(await s.Settings.Get(default));
        Assert.True(live.GetProperty("liveMode").GetBoolean());
        Assert.Equal("sk_live_…wxyz", live.GetProperty("keyHint").GetString());
    }

    [Theory]
    [InlineData("pk_test_51Beispiel0000000000000000abcd", null)]
    [InlineData("geheim", null)]
    [InlineData("sk_test_abc def", null)]
    [InlineData("sk_test_abc\r\nX-Injected: 1", null)]
    [InlineData("whsec_falschesFeld", null)]
    [InlineData(null, "sk_test_falschesFeld")]
    [InlineData(null, "geheim")]
    [InlineData(null, "whsec_mit leerzeichen")]
    public async Task Settings_validate_prefixes(string? secretKey, string? webhookSecret)
    {
        await using var db = Memory();
        var s = new Setup(db);
        await s.EnableAsync();

        Assert.IsType<BadRequestObjectResult>(await s.Settings.Update(new StripeSettingsRequest(true, secretKey, webhookSecret), default));

        Assert.Equal(Key, s.Config.Current.SecretKey);
        Assert.Equal(WebhookSecret, s.Config.Current.WebhookSecret);
    }

    [Fact]
    public async Task Settings_empty_field_keeps_the_value_and_clearing_is_explicit()
    {
        await using var db = Memory();
        var s = new Setup(db);
        // Einschalten ohne Schlüssel geht nicht
        Assert.IsType<BadRequestObjectResult>(await s.Settings.Update(new StripeSettingsRequest(true), default));
        Assert.IsType<OkObjectResult>(await s.Settings.Update(new StripeSettingsRequest(true, "rk_" + "test_" + "eingeschraenkt000000000000", WebhookSecret), default));
        await s.EnableAsync();

        await s.Settings.Update(new StripeSettingsRequest(true, "", "  "), default);
        Assert.Equal((Key, WebhookSecret), (s.Config.Current.SecretKey, s.Config.Current.WebhookSecret));

        await s.Settings.Update(new StripeSettingsRequest(true, ClearWebhookSecret: true), default);
        Assert.Equal((Key, null), (s.Config.Current.SecretKey, s.Config.Current.WebhookSecret));

        // Schlüssel entfernen und eingeschaltet lassen geht nicht; ausgeschaltet schon
        Assert.IsType<BadRequestObjectResult>(await s.Settings.Update(new StripeSettingsRequest(true, ClearSecretKey: true), default));
        Assert.Equal(Key, s.Config.Current.SecretKey);
        Assert.IsType<OkObjectResult>(await s.Settings.Update(new StripeSettingsRequest(false, ClearSecretKey: true), default));
        Assert.Null(s.Config.Current.SecretKey);
        Assert.Null((await db.SiteSettings.AsNoTracking().SingleAsync()).StripeSecretKeyEncrypted);
    }

    [Fact]
    public async Task Connection_test_reports_account_mode_and_errors_without_the_key()
    {
        await using var db = Memory();
        var s = new Setup(db);
        Assert.False(Body(await s.Settings.Test(null, default)).GetProperty("ok").GetBoolean());
        Assert.Empty(s.Stripe.Calls);
        await s.EnableAsync();

        s.Stripe.Respond = _ => (HttpStatusCode.OK, """{"id":"acct_1","object":"account","charges_enabled":false,"settings":{"dashboard":{"display_name":"Testverein e. V."}}}""");
        var ok = Body(await s.Settings.Test(new StripeTestRequest(), default));
        Assert.True(ok.GetProperty("ok").GetBoolean());
        Assert.Equal("Testverein e. V.", ok.GetProperty("accountName").GetString());
        Assert.False(ok.GetProperty("liveMode").GetBoolean());
        Assert.False(ok.GetProperty("chargesEnabled").GetBoolean());
        var call = Assert.Single(s.Stripe.Calls);
        Assert.Equal((HttpMethod.Get, "/v1/account", $"Bearer {Key}", StripeClient.ApiVersion), (call.Method, call.PathAndQuery, call.Authorization, call.Version));

        // Ein eingegebener, noch nicht gespeicherter Schlüssel wird getestet, aber nicht gespeichert
        Assert.True(Body(await s.Settings.Test(new StripeTestRequest(LiveKey), default)).GetProperty("liveMode").GetBoolean());
        Assert.Equal($"Bearer {LiveKey}", s.Stripe.Calls[^1].Authorization);
        Assert.Equal(Key, s.Config.Current.SecretKey);
        Assert.False(Body(await s.Settings.Test(new StripeTestRequest("pk_test_x"), default)).GetProperty("ok").GetBoolean());
        Assert.Equal(2, s.Stripe.Calls.Count);

        s.Stripe.Respond = _ => (HttpStatusCode.Unauthorized, Json(new { error = new { message = $"Invalid API Key provided: {Key}", type = "invalid_request_error" } }));
        var failed = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(await s.Settings.Test(new StripeTestRequest(), default)).Value, Web);
        Assert.Contains("\"ok\":false", failed);
        Assert.Contains("Invalid API Key provided", failed);
        Assert.DoesNotContain(Key, failed);

        s.Stripe.Respond = _ => throw new HttpRequestException("Verbindung abgelehnt");
        var unreachable = Body(await s.Settings.Test(new StripeTestRequest(), default));
        Assert.False(unreachable.GetProperty("ok").GetBoolean());
        Assert.DoesNotContain("Verbindung abgelehnt", unreachable.GetProperty("error").GetString());
    }

    // ── StripeConfig: wirksamer Stand und Werte für Addons ───────────────────

    /// <summary>Gültige Lizenz mit Schlüssel, die genau diese Keys freischaltet (Menge bleibt änderbar).</summary>
    static ILicenseStatus License(params string[] keys) => License(new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase));

    static ILicenseStatus License(HashSet<string> entitled)
    {
        var license = Substitute.For<ILicenseStatus>();
        license.KeyConfigured.Returns(true);
        license.CoreValid.Returns(true);
        license.EntitledAddonKeys.Returns(_ => entitled);
        license.IsAddonEntitled(Arg.Any<string>()).Returns(c => LicenseEntitlements.Allows(entitled, c.Arg<string>()));
        return license;
    }

    [Fact]
    public async Task License_switches_stripe_off_and_on_without_restart()
    {
        await using var db = Memory();
        var entitled = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Shop" };
        var license = License(entitled);
        var s = new Setup(db, license: license);
        await s.Config.ApplyAsync(db);
        await s.EnableAsync();
        var reg = await SeedAsync(db);

        // Lizenz ohne Stripe: eingeschaltet und eingerichtet, trotzdem keine neuen Zahlungen, kein Schlüssel für Addons
        Assert.False(s.Config.Current.Licensed);
        Assert.False(s.Config.Current.CanCharge);
        Assert.Null(s.Configuration["Stripe:SecretKey"]);
        Assert.Equal(Key, s.Config.Current.SecretKey);
        Assert.IsNotType<OkObjectResult>(await s.CheckoutAsync(reg));
        Assert.Null(await s.MyBookingStripeAsync(reg));

        // Freigeschaltet: wirkt beim nächsten Abgleich, ohne Neustart
        entitled.Add("Stripe");
        await s.Config.RefreshLicenseAsync();
        Assert.True(s.Config.Current.CanCharge);
        Assert.Equal((Key, "true"), (s.Configuration["Stripe:SecretKey"], s.Configuration["Stripe:WebhookConfigured"]));

        // Abgelaufenes Token: aus, bis die Lizenz wieder gültig ist
        license.CoreValid.Returns(false);
        await s.Config.RefreshLicenseAsync();
        Assert.False(s.Config.Current.CanCharge);
        license.CoreValid.Returns(true);
        await s.Config.RefreshLicenseAsync();
        Assert.True(s.Config.Current.CanCharge);

        // Wieder entzogen; die Probephase (*) schaltet Stripe nicht frei, nur der ausdrückliche Eintrag
        entitled.Remove("Stripe");
        await s.Config.RefreshLicenseAsync();
        Assert.Null(s.Configuration["Stripe:SecretKey"]);
        entitled.Add(LicenseEntitlements.All);
        await s.Config.RefreshLicenseAsync();
        Assert.False(s.Config.Current.CanCharge);

        // Ohne Lizenzschlüssel ist Stripe aus, auch wenn die Lizenz-Menge etwas anderes sagte
        license.KeyConfigured.Returns(false);
        entitled.Add("Stripe");
        await s.Config.RefreshLicenseAsync();
        Assert.False(s.Config.Current.Licensed);
    }

    [Fact]
    public void Stripe_is_off_by_default()
    {
        var noKey = Substitute.For<ILicenseStatus>();
        noKey.KeyConfigured.Returns(false);
        noKey.CoreValid.Returns(true);
        noKey.EntitledAddonKeys.Returns(new HashSet<string>());

        Assert.False(StripeConfig.Allows(noKey, development: false));
        Assert.False(StripeConfig.Allows(null, development: false));
        Assert.False(StripeConfig.Allows(License(LicenseEntitlements.All, "Shop"), development: false));
        Assert.False(StripeConfig.Allows(License(LicenseEntitlements.All), development: true));
        Assert.True(StripeConfig.Allows(License("stripe"), development: false));
        // Nur lokal (Entwicklungsumgebung ohne Schlüssel) ohne Lizenz
        Assert.True(StripeConfig.Allows(noKey, development: true));
    }

    [Fact]
    public async Task Config_writes_and_removes_addon_values_at_once()
    {
        await using var db = Memory();
        var s = new Setup(db);
        string? Secret() => s.Configuration["Stripe:SecretKey"];
        string? Hook() => s.Configuration["Stripe:WebhookConfigured"];

        await s.Config.ApplyAsync(db);
        Assert.Equal((null, "false"), (Secret(), Hook()));

        await s.EnableAsync(webhook: false);
        Assert.Equal((Key, "false"), (Secret(), Hook()));
        await s.Settings.Update(new StripeSettingsRequest(true, null, WebhookSecret), default);
        Assert.Equal((Key, "true"), (Secret(), Hook()));
        // Das Signaturgeheimnis selbst steht nie in der Konfiguration
        Assert.DoesNotContain(s.Configuration.AsEnumerable(), pair => pair.Value == WebhookSecret);

        // Ausgeschaltet: kein Schlüssel für Addons, der gespeicherte bleibt für laufende Zahlungen
        await s.Settings.Update(new StripeSettingsRequest(false), default);
        Assert.Equal((null, "false"), (Secret(), Hook()));
        Assert.False(s.Config.Current.CanCharge);
        Assert.Equal(Key, s.Config.Current.SecretKey);

        await s.Settings.Update(new StripeSettingsRequest(true, LiveKey), default);
        Assert.Equal((LiveKey, "true"), (Secret(), Hook()));

        // Ein Neustart (neuer Dienst, dieselbe Datenbank und Schlüssel) ergibt dasselbe
        var restarted = new Setup(db, s.Protection);
        await restarted.Config.ApplyAsync(db);
        Assert.Equal((LiveKey, "true"), (restarted.Configuration["Stripe:SecretKey"], restarted.Configuration["Stripe:WebhookConfigured"]));
        Assert.Equal(WebhookSecret, restarted.Config.Current.WebhookSecret);

        // Mit verlorenen Data-Protection-Schlüsseln gilt der Zugang als nicht eingerichtet, statt zu scheitern
        var lost = new Setup(db);
        await lost.Config.ApplyAsync(db);
        Assert.Equal((null, "false"), (lost.Configuration["Stripe:SecretKey"], lost.Configuration["Stripe:WebhookConfigured"]));
    }

    [Fact]
    public async Task Config_falls_back_to_preconfigured_access_until_settings_have_their_own()
    {
        await using var db = Memory();
        var s = new Setup(db, initial: new() { ["Stripe:SecretKey"] = $"{LiveKey}\n", ["Stripe:WebhookSecret"] = WebhookSecret });

        // Eingeschaltet wird immer in den Einstellungen
        await s.Config.ApplyAsync(db);
        Assert.Null(s.Configuration["Stripe:SecretKey"]);
        Assert.Null(s.Configuration["Stripe:WebhookSecret"]);
        var state = Body(await s.Settings.Get(default));
        Assert.True(state.GetProperty("hasSecretKey").GetBoolean());
        Assert.True(state.GetProperty("secretKeyFromConfig").GetBoolean());

        Assert.IsType<OkObjectResult>(await s.Settings.Update(new StripeSettingsRequest(true), default));
        Assert.Equal((LiveKey, "true"), (s.Configuration["Stripe:SecretKey"], s.Configuration["Stripe:WebhookConfigured"]));
        Assert.Equal(WebhookSecret, s.Config.Current.WebhookSecret);

        await s.Settings.Update(new StripeSettingsRequest(true, Key), default);
        Assert.Equal(Key, s.Configuration["Stripe:SecretKey"]);
        Assert.False(s.Config.Current.SecretKeyFromConfig);
        await s.Settings.Update(new StripeSettingsRequest(true, ClearSecretKey: true), default);
        Assert.Equal(LiveKey, s.Configuration["Stripe:SecretKey"]);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("sk_test_kurz", "sk_test_…")]
    [InlineData("ohneunterstrich1234567890", "ohn…7890")]
    public void Key_hint_never_shows_most_of_a_short_value(string? key, string? expected) => Assert.Equal(expected, StripeConfig.KeyHint(key));

    // ── Bezahlseite öffnen ───────────────────────────────────────────────────

    [Fact]
    public async Task Checkout_creates_session_over_the_open_amount_without_giving_the_access_code_to_stripe()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(reg.Id, paymentStatus: "unpaid", status: "open", url: "https://checkout.stripe.com/c/pay/" + SessionId)));

        Assert.Equal(50m, (await s.MyBookingStripeAsync(reg))!.Value.GetProperty("amount").GetDecimal());
        var url = Body(Assert.IsType<OkObjectResult>(await s.CheckoutAsync(reg))).GetProperty("url").GetString();

        Assert.Equal("https://checkout.stripe.com/c/pay/" + SessionId, url);
        var call = Assert.Single(s.Stripe.Calls);
        Assert.Equal((HttpMethod.Post, "/v1/checkout/sessions", $"Bearer {Key}", StripeClient.ApiVersion), (call.Method, call.PathAndQuery, call.Authorization, call.Version));
        Assert.StartsWith("larpart-", call.IdempotencyKey);
        var f = call.Form;
        Assert.Equal("payment", f["mode"]);
        Assert.Equal("eur", f["line_items[0][price_data][currency]"]);
        Assert.Equal("5000", f["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("1", f["line_items[0][quantity]"]);
        Assert.Equal("Testcon – Ticket #12 – anna Test", f["line_items[0][price_data][product_data][name]"]);
        Assert.Equal("anna@example.com", f["customer_email"]);
        Assert.Equal(reg.Id.ToString(), f["client_reference_id"]);
        foreach (var prefix in new[] { "metadata", "payment_intent_data[metadata]" })
        {
            Assert.Equal("larp-art-web", f[$"{prefix}[source]"]);
            Assert.Equal("registration", f[$"{prefix}[kind]"]);
            Assert.Equal(reg.Id.ToString(), f[$"{prefix}[registration_id]"]);
            Assert.Equal("testcon", f[$"{prefix}[event_slug]"]);
        }
        Assert.Equal("https://tickets.example/meine-buchung?stripe=success&session_id={CHECKOUT_SESSION_ID}", f["success_url"]);
        Assert.Equal("https://tickets.example/meine-buchung?stripe=cancel", f["cancel_url"]);
        Assert.Equal("de", f["locale"]);
        var expires = DateTimeOffset.FromUnixTimeSeconds(long.Parse(f["expires_at"])) - DateTimeOffset.UtcNow;
        Assert.InRange(expires, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(91));
        // Zahlungsarten bestimmt das Stripe-Dashboard; der Zugangscode geht nicht an Stripe
        Assert.DoesNotContain(f.Keys, k => k.StartsWith("payment_method_types"));
        Assert.DoesNotContain(f.Values, v => v.Contains(reg.CryptCode, StringComparison.OrdinalIgnoreCase));
        // Nichts gebucht, solange nicht bezahlt ist
        Assert.Equal(30, (await s.ReloadAsync(reg)).PaidAmount);

        // Zweiter Klick: dieselben Angaben, derselbe Idempotency-Key (Stripe liefert dann dieselbe Session)
        await s.CheckoutAsync(reg);
        if (s.Stripe.Calls[0].Form["expires_at"] == s.Stripe.Calls[1].Form["expires_at"])
            Assert.Equal(s.Stripe.Calls[0].IdempotencyKey, s.Stripe.Calls[1].IdempotencyKey);
    }

    [Theory]
    [InlineData("global-off")]
    [InlineData("no-key")]
    [InlineData("event-off")]
    [InlineData("paid")]
    [InlineData("nothing-open")]
    [InlineData("not-requested")]
    [InlineData("waitlisted")]
    [InlineData("pending-requested")]
    [InlineData("below-minimum")]
    public async Task Checkout_only_when_enabled_for_site_and_event_and_something_is_open(string scenario)
    {
        await using var db = Memory();
        var reg = await SeedAsync(db, allowStripe: scenario != "event-off",
            status: scenario switch
            {
                "paid" => "Paid", "waitlisted" => "Waitlisted", "pending-requested" => "Pending",
                _ => "PartialPayment",
            },
            paid: scenario switch { "paid" or "nothing-open" => 80, "below-minimum" => 79.60m, _ => 30 },
            requested: scenario != "not-requested");
        var s = new Setup(db);
        if (scenario != "no-key") await s.EnableAsync();
        if (scenario == "global-off") await s.Settings.Update(new StripeSettingsRequest(false), default);

        Assert.Null(await s.MyBookingStripeAsync(reg));
        Assert.Equal("stripe_unavailable", Body(Assert.IsType<ConflictObjectResult>(await s.CheckoutAsync(reg))).GetProperty("code").GetString());
        Assert.Empty(s.Stripe.Calls);
    }

    // Eingegangen, aber schon zur Zahlung aufgefordert: erst nach der Bestätigung online bezahlbar
    [Fact]
    public async Task Pending_registration_gets_the_button_only_after_confirmation()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db, status: "Pending", paid: null);
        var s = new Setup(db);
        await s.EnableAsync();
        Assert.Null(await s.MyBookingStripeAsync(reg));

        reg.UpdateStatus("Confirmed");
        await db.SaveChangesAsync();
        Assert.Equal(80m, (await s.MyBookingStripeAsync(reg))!.Value.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task Checkout_needs_the_booking_and_rejects_cancelled_ones_and_hides_stripe_errors()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var cancelled = await SeedAsync(db, status: "Cancelled", name: "bert");
        var s = new Setup(db);
        await s.EnableAsync();

        Assert.IsType<NotFoundObjectResult>(await s.Portal.StartStripeCheckout(new PaymentDataRequestBody(reg.Email, "FALSCH"),
            s.Config, s.Client, NullLogger<TicketPortalController>.Instance, default));
        Assert.IsType<BadRequestResult>(await s.Portal.StartStripeCheckout(new PaymentDataRequestBody(reg.Email, " "),
            s.Config, s.Client, NullLogger<TicketPortalController>.Instance, default));
        Assert.Equal("booking_inactive", Body(Assert.IsType<ConflictObjectResult>(await s.CheckoutAsync(cancelled))).GetProperty("code").GetString());
        Assert.Empty(s.Stripe.Calls);

        s.Stripe.Respond = _ => (HttpStatusCode.BadRequest, Json(new { error = new { message = "Interne Einzelheit von Stripe", type = "invalid_request_error" } }));
        var failed = Assert.IsType<ObjectResult>(await s.CheckoutAsync(reg));
        Assert.Equal(StatusCodes.Status502BadGateway, failed.StatusCode);
        Assert.DoesNotContain("Interne Einzelheit", JsonSerializer.Serialize(failed.Value, Web));
    }

    // ── Verbuchen ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Webhook_books_exactly_once_when_the_event_arrives_twice()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        var body = Event(Session(reg.Id));

        Assert.Equal(200, await s.SendAsync(body));
        Assert.Equal(200, await s.SendAsync(body));
        Assert.Equal(200, await s.SendAsync(Event(Session(reg.Id), StripePayments.EventAsyncSucceeded, "evt_2")));

        var after = await s.ReloadAsync(reg);
        Assert.Equal(80, after.PaidAmount);
        Assert.Equal("Paid", after.Status);
        var operation = await db.PaymentOperations.SingleAsync();
        Assert.Equal((StripePayments.OperationId(SessionId), reg.Id, 50m, $"Stripe {PaymentIntent}"), (operation.Id, operation.RegistrationId, operation.Amount, operation.Note));
        Assert.Equal(1, s.Mails);
        // Der Webhook braucht keinen Aufruf bei Stripe
        Assert.Empty(s.Stripe.Calls);
    }

    [Fact]
    public async Task Confirmation_and_webhook_together_book_once()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        // Bei der Rückkehr kommt die Zahlung als Objekt (expand), im Webhook nur ihre Kennung
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(reg.Id, paymentIntent: new { id = PaymentIntent, status = "succeeded" })));

        Assert.Equal("paid", Body(Assert.IsType<OkObjectResult>(await s.ConfirmAsync(reg))).GetProperty("state").GetString());
        Assert.Equal(200, await s.SendAsync(Event(Session(reg.Id))));
        Assert.Equal("paid", Body(Assert.IsType<OkObjectResult>(await s.ConfirmAsync(reg))).GetProperty("state").GetString());

        Assert.Equal(80, (await s.ReloadAsync(reg)).PaidAmount);
        Assert.Equal($"Stripe {PaymentIntent}", (await db.PaymentOperations.SingleAsync()).Note);
        Assert.Equal(1, s.Mails);
        Assert.All(s.Stripe.Calls, c => Assert.Equal((HttpMethod.Get, $"/v1/checkout/sessions/{SessionId}?expand%5B%5D=payment_intent"), (c.Method, c.PathAndQuery)));
    }

    [Fact]
    public async Task Confirmation_alone_books_without_a_webhook_secret()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db, status: "Confirmed", paid: null);
        var s = new Setup(db);
        await s.EnableAsync(webhook: false);
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(reg.Id, amount: 8000)));

        Assert.Equal("paid", Body(await s.ConfirmAsync(reg)).GetProperty("state").GetString());

        var after = await s.ReloadAsync(reg);
        Assert.Equal((80m, "Paid"), (after.PaidAmount, after.Status));
        // Ohne Webhook-Geheimnis nimmt der Webhook nichts an
        Assert.Equal(503, await s.SendAsync(Event(Session(reg.Id, id: "cs_test_zweite"))));
        Assert.Equal(80, (await s.ReloadAsync(reg)).PaidAmount);
    }

    [Theory]
    [InlineData("foreign-source")]
    [InlineData("foreign-kind")]
    [InlineData("no-registration")]
    [InlineData("unknown-registration")]
    [InlineData("deleted-registration")]
    [InlineData("wrong-currency")]
    [InlineData("zero-amount")]
    [InlineData("unpaid")]
    [InlineData("no-payment-required")]
    [InlineData("expired-event")]
    [InlineData("failed-event")]
    [InlineData("other-event")]
    [InlineData("other-object")]
    public async Task Webhook_does_not_book_what_is_not_a_paid_ticket_payment_in_euro(string scenario)
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        if (scenario == "deleted-registration")
        {
            reg.IsDeleted = true;
            await db.SaveChangesAsync();
        }
        var body = scenario switch
        {
            "foreign-source" => Event(Session(reg.Id, source: "shop-addon")),
            "foreign-kind" => Event(Session(reg.Id, kind: "order")),
            "no-registration" => Event(Session(null)),
            "unknown-registration" => Event(Session(Guid.NewGuid())),
            "wrong-currency" => Event(Session(reg.Id, currency: "usd")),
            "zero-amount" => Event(Session(reg.Id, amount: 0)),
            "unpaid" => Event(Session(reg.Id, paymentStatus: "unpaid")),
            "no-payment-required" => Event(Session(reg.Id, paymentStatus: "no_payment_required")),
            "expired-event" => Event(Session(reg.Id), StripePayments.EventExpired),
            "failed-event" => Event(Session(reg.Id), StripePayments.EventAsyncFailed),
            "other-event" => Event(Session(reg.Id), "payment_intent.succeeded"),
            "other-object" => Json(new { id = "evt_1", type = StripePayments.EventCompleted, data = new { @object = new { id = "pi_1", @object = "payment_intent" } } }),
            _ => Event(Session(reg.Id)),
        };

        // Angenommen (kein erneutes Zustellen), aber nicht gebucht
        Assert.Equal(200, await s.SendAsync(body));

        Assert.Equal(30, (await s.ReloadAsync(reg)).PaidAmount);
        Assert.Empty(db.PaymentOperations);
        Assert.Equal(0, s.Mails);
    }

    [Fact]
    public async Task Webhook_rejects_bad_signature_oversized_body_and_non_json()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        var body = Event(Session(reg.Id));
        var bytes = Encoding.UTF8.GetBytes(body);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        Assert.Equal(400, await s.SendAsync(body, StripeSignature.HeaderFor(bytes, "whsec_falsch", now)));
        Assert.Equal(400, await s.SendAsync(body, StripeSignature.HeaderFor(bytes, WebhookSecret, now - 3600)));
        Assert.Equal(400, await s.SendAsync(body, ""));
        Assert.Equal(400, await s.SendAsync(body + " ", StripeSignature.HeaderFor(bytes, WebhookSecret, now)));
        Assert.Equal(400, await s.SendAsync("kein json"));
        Assert.Equal(400, await s.SendAsync("[1,2]"));
        Assert.Equal(400, await s.SendAsync("{\"id\":\"evt_1\"}"));
        Assert.Equal(413, await s.SendAsync(new string(' ', StripeWebhookController.MaxBodyBytes + 1)));

        Assert.Equal(30, (await s.ReloadAsync(reg)).PaidAmount);
    }

    [Fact]
    public async Task Webhook_still_books_a_running_payment_after_stripe_was_switched_off()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        await s.Settings.Update(new StripeSettingsRequest(false), default);

        Assert.Equal(200, await s.SendAsync(Event(Session(reg.Id), StripePayments.EventAsyncSucceeded)));

        Assert.Equal(80, (await s.ReloadAsync(reg)).PaidAmount);
    }

    [Fact]
    public async Task Webhook_does_not_book_a_test_payment_while_a_live_key_is_set()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync(key: LiveKey);

        // Session(...) trägt livemode = false
        Assert.Equal(200, await s.SendAsync(Event(Session(reg.Id))));
        Assert.Equal(30, (await s.ReloadAsync(reg)).PaidAmount);

        // Umgekehrt (echte Zahlung, inzwischen Testschlüssel) wird gebucht: Das Geld ist geflossen
        await s.EnableAsync();
        Assert.Equal(200, await s.SendAsync(Event(Session(reg.Id)).Replace("\"livemode\":false", "\"livemode\":true")));
        Assert.Equal(80, (await s.ReloadAsync(reg)).PaidAmount);
    }

    [Fact]
    public async Task Payment_for_a_cancelled_booking_is_recorded_without_reviving_it()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db, status: "Cancelled");
        var s = new Setup(db);
        await s.EnableAsync();

        Assert.Equal(200, await s.SendAsync(Event(Session(reg.Id))));

        var after = await s.ReloadAsync(reg);
        Assert.Equal((80m, "Cancelled"), (after.PaidAmount, after.Status));
        Assert.Equal(0, s.Mails);
    }

    [Fact]
    public async Task Confirmation_rejects_a_session_of_another_booking()
    {
        await using var db = Memory();
        var anna = await SeedAsync(db);
        var bert = await SeedAsync(db, name: "bert");
        var s = new Setup(db);
        await s.EnableAsync();

        // Bezahlte Session von Bert, vorgelegt mit Annas Zugang
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(bert.Id)));
        Assert.Equal("stripe_session_unknown", Body(Assert.IsType<NotFoundObjectResult>(await s.ConfirmAsync(anna))).GetProperty("code").GetString());
        // Session eines Addons bzw. ohne Zuordnung
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(anna.Id, source: "shop-addon")));
        Assert.IsType<NotFoundObjectResult>(await s.ConfirmAsync(anna));
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(null)));
        Assert.IsType<NotFoundObjectResult>(await s.ConfirmAsync(anna));
        // Stripe antwortet mit einer anderen Session als der angefragten
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(anna.Id, id: "cs_test_andere")));
        Assert.IsType<NotFoundObjectResult>(await s.ConfirmAsync(anna));
        // Stripe kennt die Session nicht
        s.Stripe.Respond = _ => (HttpStatusCode.NotFound, """{"error":{"message":"No such checkout.session","type":"invalid_request_error","code":"resource_missing"}}""");
        Assert.IsType<NotFoundObjectResult>(await s.ConfirmAsync(anna));

        Assert.Equal(30, (await s.ReloadAsync(anna)).PaidAmount);
        Assert.Equal(30, (await s.ReloadAsync(bert)).PaidAmount);
        Assert.Empty(db.PaymentOperations);

        // Ohne gültigen Zugang bzw. mit einer Kennung, die keine Session ist, fragt niemand bei Stripe an
        var calls = s.Stripe.Calls.Count;
        Assert.IsType<NotFoundObjectResult>(await s.Portal.ConfirmStripeCheckout(new StripeConfirmRequest(anna.Email, "FALSCH", SessionId),
            s.Config, s.Client, s.Payments, NullLogger<TicketPortalController>.Instance, default));
        foreach (var invalid in new[] { null, "", "pi_123", "cs_test_", "cs_test_a/../b", "cs_test_a?x=1", "cs_test_" + new string('a', 300) })
            Assert.IsType<BadRequestResult>(await s.ConfirmAsync(anna, invalid!));
        Assert.Equal(calls, s.Stripe.Calls.Count);
    }

    [Theory]
    [InlineData("complete", "unpaid", "processing", "pending")]
    [InlineData("complete", "unpaid", "requires_payment_method", "failed")]
    [InlineData("open", "unpaid", null, "open")]
    [InlineData("expired", "unpaid", null, "failed")]
    public async Task Confirmation_tells_pending_open_and_failed_apart_without_booking(string status, string paymentStatus, string? intentStatus, string expected)
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(reg.Id, paymentStatus: paymentStatus, status: status,
            paymentIntent: intentStatus == null ? PaymentIntent : new { id = PaymentIntent, status = intentStatus })));

        Assert.Equal(expected, Body(Assert.IsType<OkObjectResult>(await s.ConfirmAsync(reg))).GetProperty("state").GetString());

        Assert.Equal(30, (await s.ReloadAsync(reg)).PaidAmount);
        Assert.Empty(db.PaymentOperations);
    }

    [Fact]
    public async Task Confirmation_does_not_book_a_wrong_currency_and_hides_stripe_outages()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();

        s.Stripe.Respond = _ => (HttpStatusCode.OK, Json(Session(reg.Id, currency: "usd")));
        Assert.Equal("failed", Body(await s.ConfirmAsync(reg)).GetProperty("state").GetString());
        s.Stripe.Respond = _ => (HttpStatusCode.InternalServerError, "<html>kaputt</html>");
        Assert.Equal(StatusCodes.Status502BadGateway, Assert.IsType<ObjectResult>(await s.ConfirmAsync(reg)).StatusCode);

        Assert.Equal(30, (await s.ReloadAsync(reg)).PaidAmount);
    }

    [Fact]
    public void Operation_id_is_derived_from_the_session_and_stable()
    {
        Assert.Equal(StripePayments.OperationId(SessionId), StripePayments.OperationId(SessionId));
        Assert.NotEqual(StripePayments.OperationId(SessionId), StripePayments.OperationId(SessionId + "x"));
        Assert.NotEqual(Guid.Empty, StripePayments.OperationId(SessionId));
        Assert.True(StripePayments.IsSessionId(SessionId));
        Assert.True(StripePayments.IsSessionId("cs_live_a1B2"));
        Assert.False(StripePayments.IsSessionId("cs_test_a1B2\n"));
    }

    // ── Weiterreichen an Addons ──────────────────────────────────────────────

    [Fact]
    public async Task Verified_events_reach_every_addon_handler_and_a_failing_one_makes_stripe_retry()
    {
        await using var db = Memory();
        var reg = await SeedAsync(db);
        var s = new Setup(db);
        await s.EnableAsync();
        var seen = new List<string>();
        Task First(string type, JsonElement stripeEvent, CancellationToken ct)
        {
            seen.Add($"1:{type}:{stripeEvent.GetProperty("id").GetString()}:{stripeEvent.GetProperty("data").GetProperty("object").GetProperty("metadata").GetProperty("source").GetString()}");
            return Task.CompletedTask;
        }
        Task Failing(string type, JsonElement stripeEvent, CancellationToken ct) => throw new InvalidOperationException("Addon kaputt");
        Task Last(string type, JsonElement stripeEvent, CancellationToken ct)
        {
            seen.Add($"3:{type}");
            return Task.CompletedTask;
        }

        // Fremde Quelle und unbekannter Typ: Der Kern bucht nichts, Addons bekommen das Ereignis trotzdem
        Assert.Equal(200, await s.SendAsync(Event(Session(null, source: "shop-addon"), "charge.refunded", "evt_7"), null, First, Last));
        Assert.Equal(["1:charge.refunded:evt_7:shop-addon", "3:charge.refunded"], seen);

        // Ein Verarbeiter wirft: 500, die anderen laufen trotzdem, und die Ticketzahlung ist gebucht
        seen.Clear();
        Assert.Equal(500, await s.SendAsync(Event(Session(reg.Id)), null, First, Failing, Last));
        Assert.Equal(["1:checkout.session.completed:evt_1:larp-art-web", "3:checkout.session.completed"], seen);
        Assert.Equal(80, (await s.ReloadAsync(reg)).PaidAmount);

        // Stripe wiederholt: jetzt ohne Fehler, gebucht wird kein zweites Mal
        Assert.Equal(200, await s.SendAsync(Event(Session(reg.Id)), null, First, Last));
        Assert.Equal(80, (await s.ReloadAsync(reg)).PaidAmount);

        // Ohne gültige Signatur erfährt kein Addon etwas
        seen.Clear();
        Assert.Equal(400, await s.SendAsync(Event(Session(reg.Id)), "t=1,v1=00", First, Last));
        Assert.Empty(seen);
    }

    // ── Gleichzeitig (echte Postgres) ────────────────────────────────────────

    [PostgresFact]
    public async Task Parallel_webhook_and_confirmation_book_once()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        Registration reg;
        await using (var db = test.Open()) reg = await SeedAsync(db);
        var outbox = Substitute.For<IEmailOutboxService>();
        var session = StripeCheckoutSession.From(JsonSerializer.SerializeToElement(Session(reg.Id)))!;

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = test.Open();
            var s = new Setup(db);
            var booked = await s.Payments.BookAsync(session, default);
            return (booked, s.Mails);
        }));

        Assert.Equal(1, results.Count(r => r.booked == StripeBooking.Booked));
        Assert.Equal(19, results.Count(r => r.booked == StripeBooking.AlreadyBooked));
        Assert.Equal(1, results.Sum(r => r.Mails));
        await using var check = test.Open();
        Assert.Equal(80, (await check.Registrations.SingleAsync(r => r.Id == reg.Id)).PaidAmount);
        Assert.Equal(50, (await check.PaymentOperations.SingleAsync()).Amount);
    }
}
