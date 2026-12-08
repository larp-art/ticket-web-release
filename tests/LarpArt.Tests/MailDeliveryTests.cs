using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace LarpArt.Tests;

// Mailversand: Fehler kommen beim Aufrufer und im Postausgang an, ohne die auslösende Aktion abzubrechen, und keine Mail geht doppelt raus
public class MailDeliveryTests
{
    static AppDbContext Memory(string? name = null) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name ?? Guid.NewGuid().ToString()).Options);

    static JsonElement Body(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    static EmailSendException Failure(EmailFailure kind) => new(kind, $"Testfehler {kind}");

    // ── SMTP ─────────────────────────────────────────────────────────────────

    sealed class TestSmtp(AppDbContext db, IConfiguration config, ISmtpClient client)
        : SmtpEmailService(db, config, new EphemeralDataProtectionProvider(), NullLogger<SmtpEmailService>.Instance)
    {
        protected override ISmtpClient CreateClient() => client;
    }

    const string Password = "geheimes-Passwort";

    static (SmtpEmailService Service, ISmtpClient Client) Smtp(bool configured = true)
    {
        var client = Substitute.For<ISmtpClient>();
        var values = configured
            ? new Dictionary<string, string?> { ["Email:Host"] = "mail.example.com", ["Email:Username"] = "orga@example.com", ["Email:Password"] = Password }
            : [];
        return (new TestSmtp(Memory(), new ConfigurationBuilder().AddInMemoryCollection(values).Build(), client), client);
    }

    static Task SendAsync(SmtpEmailService service, string to = "max@example.com", CancellationToken ct = default) =>
        service.SendAsync(to, "Betreff", "<p>Text</p>", ct);

    [Fact]
    public async Task Smtp_without_configuration_reports_it()
    {
        var (service, client) = Smtp(configured: false);
        var ex = await Assert.ThrowsAsync<EmailSendException>(() => SendAsync(service));
        Assert.Equal(EmailFailure.Server, ex.Kind);
        Assert.Contains("Kein SMTP-Server", ex.Message);
        Assert.Empty(client.ReceivedCalls());
    }

    [Fact]
    public async Task Smtp_rejected_login_is_a_server_failure_without_secrets()
    {
        var (service, client) = Smtp();
        client.AuthenticateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new AuthenticationException($"535 abgelehnt: orga@example.com / {Password}"));
        var ex = await Assert.ThrowsAsync<EmailSendException>(() => SendAsync(service));
        Assert.Equal(EmailFailure.Server, ex.Kind);
        Assert.Contains("Anmeldung", ex.Message);
        Assert.DoesNotContain(Password, ex.Message);
        Assert.DoesNotContain("orga@example.com", ex.Message);
    }

    [Fact]
    public async Task Smtp_unreachable_server_is_a_server_failure()
    {
        var (service, client) = Smtp();
        client.ConnectAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<SecureSocketOptions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new System.Net.Sockets.SocketException(10061));
        Assert.Equal(EmailFailure.Server, (await Assert.ThrowsAsync<EmailSendException>(() => SendAsync(service))).Kind);
    }

    public static TheoryData<Exception, EmailFailure> SendFailures => new()
    {
        { new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "unknown user"), EmailFailure.Message },
        { new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, "spam"), EmailFailure.Message },
        { new SmtpCommandException(SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable, "sender"), EmailFailure.Server },
        { new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.ServiceNotAvailable, "closing"), EmailFailure.Server },
        { new IOException("abgerissen"), EmailFailure.Unclear },
        { new SmtpProtocolException("abgerissen"), EmailFailure.Unclear },
        { new OperationCanceledException(), EmailFailure.Unclear },
    };

    [Theory]
    [MemberData(nameof(SendFailures))]
    public async Task Smtp_failure_while_sending_is_classified(Exception thrown, EmailFailure expected)
    {
        var (service, client) = Smtp();
        client.SendAsync(Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>()).ThrowsAsync(thrown);
        Assert.Equal(expected, (await Assert.ThrowsAsync<EmailSendException>(() => SendAsync(service))).Kind);
    }

    [Fact]
    public async Task Smtp_invalid_recipient_only_affects_this_mail()
    {
        var (service, _) = Smtp();
        Assert.Equal(EmailFailure.Message, (await Assert.ThrowsAsync<EmailSendException>(() => SendAsync(service, "keine adresse"))).Kind);
    }

    [Fact]
    public async Task Smtp_accepted_mail_counts_as_sent_even_if_disconnecting_fails()
    {
        var (service, client) = Smtp();
        client.DisconnectAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("abgerissen"));
        await SendAsync(service);
        await client.Received(1).SendAsync(Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>());
    }

    [Fact]
    public async Task Smtp_cancelled_request_does_not_interrupt_the_handover()
    {
        var (service, client) = Smtp();
        using var request = new CancellationTokenSource();
        client.SendAsync(Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>()).Returns(c =>
        {
            request.Cancel();
            c.Arg<CancellationToken>().ThrowIfCancellationRequested();
            return Task.FromResult("250 ok");
        });
        await SendAsync(service, ct: request.Token);
    }

    // ── Postausgang: sofort senden ───────────────────────────────────────────

    static IEmailService Mailer(Func<string, Exception?>? failure = null)
    {
        var mailer = Substitute.For<IEmailService>();
        mailer.SendAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(c =>
            failure?.Invoke(c.ArgAt<string>(0)) is { } ex ? Task.FromException(ex) : Task.CompletedTask);
        return mailer;
    }

    static int Sends(IEmailService mailer) => mailer.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IEmailService.SendAsync));

    [Theory]
    [InlineData(EmailFailure.Server, "Failed")]
    [InlineData(EmailFailure.Message, "Failed")]
    [InlineData(EmailFailure.Unclear, "Unclear")]
    public async Task Immediate_mail_reports_the_failure_without_throwing(EmailFailure kind, string status)
    {
        await using var db = Memory();
        var failure = await new EmailOutboxService(db, Mailer(_ => Failure(kind)))
            .QueueAsync("max@example.com", "Betreff", "<p/>", "Test", sendImmediately: true);
        Assert.Equal(kind, failure!.Kind);
        var entry = Assert.Single(db.EmailOutbox);
        Assert.Equal((status, failure.Message, null), (entry.Status, entry.Error, entry.SentAt));
    }

    [Fact]
    public async Task Unexpected_error_neither_throws_nor_leaks_into_the_outbox()
    {
        await using var db = Memory();
        var failure = await new EmailOutboxService(db, Mailer(_ => new InvalidOperationException($"Passwort {Password}")))
            .QueueAsync("max@example.com", "Betreff", "<p/>", "Test", sendImmediately: true);
        Assert.NotNull(failure);
        Assert.Equal("Failed", db.EmailOutbox.Single().Status);
        Assert.DoesNotContain(Password, db.EmailOutbox.Single().Error);
    }

    [Fact]
    public async Task Immediate_mail_is_claimed_while_sending_and_then_sent()
    {
        var name = Guid.NewGuid().ToString();
        await using var db = Memory(name);
        var during = "";
        var mailer = Mailer(_ => { using var other = Memory(name); during = other.EmailOutbox.Single().Status; return null; });
        Assert.Null(await new EmailOutboxService(db, mailer).QueueAsync("max@example.com", "Betreff", "<p/>", "Test", sendImmediately: true));
        Assert.Equal("Sending", during);
        Assert.Equal("Sent", db.EmailOutbox.Single().Status);
        Assert.NotNull(db.EmailOutbox.Single().SentAt);
    }

    // ── Postausgang: alle senden ─────────────────────────────────────────────

    static EmailOutbox Entry(string to, string status = "Pending", int minutesAgo = 5) => new()
    {
        Id = Guid.NewGuid(), To = to, Subject = "Betreff", HtmlBody = "<p/>", Label = to, Status = status,
        CreatedAt = DateTime.UtcNow.AddMinutes(-minutesAgo),
    };

    static EmailOutboxController Outbox(AppDbContext db, IEmailService mailer) => new(db, mailer, Substitute.For<IPermissionService>())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test")),
            },
        },
    };

    static string StatusOf(AppDbContext db, string to) => db.EmailOutbox.AsNoTracking().Single(e => e.To == to).Status;

    [Fact]
    public async Task Failed_mail_is_kept_visible_and_goes_out_after_requeue()
    {
        await using var db = Memory();
        db.AddRange(Entry("kaputt@example.com", minutesAgo: 9), Entry("gut@example.com"));
        await db.SaveChangesAsync();
        var broken = true;
        var mailer = Mailer(to => broken && to.StartsWith("kaputt") ? Failure(EmailFailure.Message) : null);
        var outbox = Outbox(db, mailer);

        var first = Body(await outbox.SendAll(default));
        Assert.Equal((1, 1, 0, false), (first.GetProperty("sent").GetInt32(), first.GetProperty("failed").GetInt32(),
            first.GetProperty("remaining").GetInt32(), first.GetProperty("stopped").GetBoolean()));
        // Nicht von selbst wiederholen, sonst liefe "Alle senden" endlos
        Assert.Equal(0, Body(await outbox.SendAll(default)).GetProperty("failed").GetInt32());
        Assert.Equal(2, Sends(mailer));

        var count = Body(await outbox.GetCount(default));
        Assert.Equal((0, 1), (count.GetProperty("count").GetInt32(), count.GetProperty("failed").GetInt32()));
        var item = Assert.Single(Body(await outbox.GetAll(default)).EnumerateArray());
        Assert.Equal(("Failed", "Testfehler Message"), (item.GetProperty("status").GetString(), item.GetProperty("error").GetString()));

        broken = false;
        Assert.Equal(1, Body(await outbox.Requeue(null, default)).GetProperty("count").GetInt32());
        Assert.Equal(1, Body(await outbox.SendAll(default)).GetProperty("sent").GetInt32());
        Assert.Equal("Sent", StatusOf(db, "kaputt@example.com"));
        Assert.Null(db.EmailOutbox.Single(e => e.To == "kaputt@example.com").Error);
    }

    [Fact]
    public async Task Unusable_server_stops_after_the_first_mail_and_keeps_the_rest_waiting()
    {
        await using var db = Memory();
        for (var i = 0; i < 5; i++) db.Add(Entry($"p{i}@example.com", minutesAgo: 10 - i));
        await db.SaveChangesAsync();
        var mailer = Mailer(_ => Failure(EmailFailure.Server));

        var result = Body(await Outbox(db, mailer).SendAll(default));

        Assert.Equal(1, Sends(mailer));
        Assert.True(result.GetProperty("stopped").GetBoolean());
        Assert.Equal("Testfehler Server", result.GetProperty("error").GetString());
        Assert.Equal((1, 4), (result.GetProperty("failed").GetInt32(), result.GetProperty("remaining").GetInt32()));
        Assert.Equal("Failed", StatusOf(db, "p0@example.com"));
    }

    [Fact]
    public async Task Sends_in_limited_batches()
    {
        await using var db = Memory();
        for (var i = 0; i < EmailOutboxController.BatchSize + 3; i++) db.Add(Entry($"p{i}@example.com"));
        await db.SaveChangesAsync();
        var outbox = Outbox(db, Mailer());
        Assert.Equal(3, Body(await outbox.SendAll(default)).GetProperty("remaining").GetInt32());
        Assert.Equal(3, Body(await outbox.SendAll(default)).GetProperty("sent").GetInt32());
    }

    [Fact]
    public async Task Aborted_request_still_stores_what_was_sent_and_stops()
    {
        await using var db = Memory();
        db.AddRange(Entry("eins@example.com", minutesAgo: 9), Entry("zwei@example.com"));
        await db.SaveChangesAsync();
        using var request = new CancellationTokenSource();
        var mailer = Mailer(_ => { request.Cancel(); return null; });

        // Die abschließende Zählung darf am Abbruch scheitern, die Antwort liest ohnehin niemand mehr
        try { await Outbox(db, mailer).SendAll(request.Token); } catch (OperationCanceledException) { }

        Assert.Equal(1, Sends(mailer));
        Assert.Equal("Sent", StatusOf(db, "eins@example.com"));
        Assert.Equal("Pending", StatusOf(db, "zwei@example.com"));
    }

    [Fact]
    public async Task One_time_mails_are_never_listed_or_requeued()
    {
        await using var db = Memory();
        await new EmailOutboxService(db, Mailer(_ => Failure(EmailFailure.Message)))
            .QueueAsync("max@example.com", "Dein Anmeldecode: 123456", "<p/>", "Anmeldecode", sendImmediately: true, noResend: true);
        var outbox = Outbox(db, Mailer());
        Assert.Empty(Body(await outbox.GetAll(default)).EnumerateArray());
        Assert.Equal(0, Body(await outbox.Requeue(null, default)).GetProperty("count").GetInt32());
        Assert.IsType<NotFoundResult>(await outbox.Requeue(db.EmailOutbox.Single().Id, default));
    }

    [Fact]
    public async Task Interrupted_mail_is_released_but_never_sent_again_by_itself()
    {
        await using var db = Memory();
        var stuck = Entry("haengt@example.com", "Sending", minutesAgo: 30);
        stuck.ClaimedAt = DateTime.UtcNow - EmailOutboxDelivery.ClaimTimeout - TimeSpan.FromMinutes(1);
        var active = Entry("laeuft@example.com", "Sending");
        active.ClaimedAt = DateTime.UtcNow;
        db.AddRange(stuck, active);
        await db.SaveChangesAsync();
        var mailer = Mailer();
        var outbox = Outbox(db, mailer);

        Assert.Equal(1, Body(await outbox.GetCount(default)).GetProperty("failed").GetInt32());
        Assert.Equal(("Unclear", "Sending"), (StatusOf(db, stuck.To), StatusOf(db, active.To)));
        // Weder "Alle senden" noch "Alle wieder einreihen" fassen sie an, nur ausdrücklich einzeln
        Assert.Equal(0, Body(await outbox.Requeue(null, default)).GetProperty("count").GetInt32());
        await outbox.SendAll(default);
        Assert.Equal(0, Sends(mailer));
        await outbox.Requeue(stuck.Id, default);
        await outbox.SendAll(default);
        Assert.Equal(1, Sends(mailer));
        Assert.IsType<NotFoundResult>(await outbox.Requeue(active.Id, default));
    }

    [Fact]
    public async Task Only_one_process_can_claim_a_mail()
    {
        var name = Guid.NewGuid().ToString();
        await using var first = Memory(name);
        await using var second = Memory(name);
        first.Add(Entry("max@example.com"));
        await first.SaveChangesAsync();

        var mine = await first.EmailOutbox.SingleAsync();
        var other = await second.EmailOutbox.SingleAsync();
        Assert.True(await EmailOutboxDelivery.TryClaimAsync(first, mine));
        Assert.False(await EmailOutboxDelivery.TryClaimAsync(second, other));
    }

    [Fact]
    public async Task Mail_cannot_be_removed_while_it_is_being_sent()
    {
        var name = Guid.NewGuid().ToString();
        await using var db = Memory(name);
        var entry = Entry("max@example.com");
        db.Add(entry);
        await db.SaveChangesAsync();
        await using (var other = Memory(name))
            await EmailOutboxDelivery.TryClaimAsync(other, await other.EmailOutbox.SingleAsync());

        db.EmailOutbox.Remove(entry);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task Parallel_send_all_sends_every_mail_exactly_once()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        await using (var db = test.Open())
        {
            for (var i = 0; i < 60; i++) db.Add(Entry($"p{i}@example.com"));
            await db.SaveChangesAsync();
        }
        var sent = new System.Collections.Concurrent.ConcurrentBag<string>();
        var mailer = Mailer(to => { Thread.Sleep(2); sent.Add(to); return null; });

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            for (var round = 0; round < 30; round++)
            {
                await using var db = test.Open();
                if (Body(await Outbox(db, mailer).SendAll(default)).GetProperty("remaining").GetInt32() == 0) return;
            }
        })));

        Assert.Equal(60, sent.Count);
        Assert.Equal(60, sent.Distinct().Count());
        await using var check = test.Open();
        Assert.Equal(60, await check.EmailOutbox.CountAsync(e => e.Status == "Sent"));
        Assert.Equal(0, Body(await Outbox(check, mailer).GetCount(default)).GetProperty("failed").GetInt32());
    }

    [PostgresFact]
    public async Task New_mail_replaces_failed_ones_of_the_same_kind()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        await using var db = test.Open();
        var reg = Guid.NewGuid();
        EmailOutbox Add(string to, string type, string status)
        {
            var entry = Entry(to, status);
            (entry.RegistrationId, entry.EmailType) = (reg, type);
            db.Add(entry);
            return entry;
        }
        var failedInfomail = Add("max@example.com", "Infomail:1", "Failed");
        var otherInfomail = Add("max@example.com", "Infomail:2", "Failed");
        var waitingInfomail = Add("max@example.com", "Infomail:1", "Pending");
        var oldStatus = Add("alt@example.com", "StatusChange", "Failed");
        var waitingStatus = Add("max@example.com", "StatusChange", "Pending");
        await db.SaveChangesAsync();

        var service = new EmailOutboxService(db, Mailer());
        await service.QueueAsync("max@example.com", "Betreff", "<p/>", "Neu", reg, "Infomail:1");
        await service.QueueAsync("max@example.com", "Betreff", "<p/>", "Neu", reg, "StatusChange");

        db.ChangeTracker.Clear();
        async Task<string> StatusAsync(EmailOutbox e) => (await db.EmailOutbox.SingleAsync(x => x.Id == e.Id)).Status;
        Assert.Equal("Superseded", await StatusAsync(failedInfomail));
        Assert.Equal("Failed", await StatusAsync(otherInfomail));
        Assert.Equal("Pending", await StatusAsync(waitingInfomail));
        Assert.Equal("Superseded", await StatusAsync(oldStatus));
        Assert.Equal("Superseded", await StatusAsync(waitingStatus));
    }

    // ── Infomails ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Failed", false)]
    [InlineData("Superseded", false)]
    [InlineData("Pending", true)]
    [InlineData("Sending", true)]
    [InlineData("Sent", true)]
    [InlineData("Unclear", true)]   // kann angekommen sein, nicht von selbst noch einmal
    public async Task Infomail_counts_as_sent_only_if_it_is_not_known_to_have_failed(string status, bool sent)
    {
        await using var db = Memory();
        var ev = new Event { Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon" };
        var reg = new Registration { Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Max", LastName = "Test", Email = "max@example.com", Status = "Paid" };
        var template = new InfomailTemplate { Id = Guid.NewGuid(), Name = "Anreise" };
        var mail = Entry("max@example.com", status);
        (mail.RegistrationId, mail.EmailType) = (reg.Id, $"Infomail:{template.Id}");
        db.AddRange(ev, reg, template, mail);
        await db.SaveChangesAsync();
        var permissions = Substitute.For<IPermissionService>();
        permissions.IsAdmin(default!).ReturnsForAnyArgs(true);
        var controller = new InfomailController(db, Substitute.For<IEmailOutboxService>(), Substitute.For<IConfiguration>(), permissions,
            new LarpArt.Api.Telemetry.TelemetryRecorder(TimeProvider.System));

        var result = Body(await controller.GetRecipients(template.Id, "testcon", default));

        Assert.Equal(sent ? 1 : 0, result.GetProperty("alreadySent").GetInt32());
    }

    // ── Einladungen zu einer Veranstaltung ───────────────────────────────────

    [Fact]
    public async Task Invitation_is_only_marked_as_sent_if_the_mail_went_out()
    {
        await using var db = Memory();
        var ev = new Event { Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon" };
        db.Add(ev);
        foreach (var name in new[] { "gut", "kaputt" })
            db.Add(new EventInvitation { Id = Guid.NewGuid(), EventId = ev.Id, Email = $"{name}@example.com" });
        await db.SaveChangesAsync();
        var templates = Substitute.For<IEmailTemplateService>();
        templates.EventInvitationEmail(default!, default!, default!, default).ReturnsForAnyArgs(new EmailContent("Einladung", "<p/>"));
        var mailer = Mailer(to => to.StartsWith("kaputt") ? Failure(EmailFailure.Message) : null);
        var controller = new EventsController(db, new EmailOutboxService(db, mailer), templates, Substitute.For<IConfiguration>(),
            Substitute.For<IPermissionService>());

        var result = Body(await controller.SendInvitations(ev.Id, new SendInvitationsRequest(true, null, null), default));

        Assert.Equal((1, 1, "Testfehler Message"), (result.GetProperty("sent").GetInt32(), result.GetProperty("failed").GetInt32(),
            result.GetProperty("error").GetString()));
        Assert.True(db.EventInvitations.Single(i => i.Email == "gut@example.com").InvitationSent);
        var failed = db.EventInvitations.Single(i => i.Email == "kaputt@example.com");
        Assert.Equal((false, null), (failed.InvitationSent, failed.SentAt));
    }
}
