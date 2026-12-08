using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// "Zahlung erfassen" mit Vorgangskennung (operationId, z. B. vom Bankabgleich): Wiederholungen buchen nicht noch einmal
public class PaymentOperationTests
{
    static readonly Guid Operation = Guid.Parse("11111111-2222-3333-4444-555555555555");

    static AppDbContext Memory() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    // Zwei bestätigte Tickets zu je 100 €
    static async Task<(Guid A, Guid B)> SeedAsync(AppDbContext db)
    {
        var ev = new Event
        {
            Id = Guid.NewGuid(), Title = "Testcon", Slug = "testcon", IsPublished = true,
            StartDate = DateTime.UtcNow.AddDays(60), EndDate = DateTime.UtcNow.AddDays(62),
        };
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler", Price = 100 };
        ev.ParticipantCategories.Add(cat);
        db.Events.Add(ev);
        Registration Reg(string name) => new()
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = name, LastName = "Test", Email = $"{name}@example.com", CryptCode = name,
            ParticipantCategoryId = cat.Id, Status = "Confirmed", CreatedAt = DateTime.UtcNow.AddDays(-10),
            BirthDate = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        var (a, b) = (Reg("anna"), Reg("bert"));
        db.Registrations.AddRange(a, b);
        await db.SaveChangesAsync();
        return (a.Id, b.Id);
    }

    static IPermissionService Permissions(bool allowed = true)
    {
        var permissions = Substitute.For<IPermissionService>();
        permissions.HasTicketPermissionAsync(default!, default, default, default).ReturnsForAnyArgs(allowed);
        return permissions;
    }

    static RegistrationsController Controller(AppDbContext db, IEmailOutboxService? outbox = null, bool allowed = true)
    {
        outbox ??= Substitute.For<IEmailOutboxService>();
        var config = Substitute.For<IConfiguration>();
        var templates = Substitute.For<IEmailTemplateService>();
        templates.StatusChange(default!, default!, default!, default!, default, default!, default, default, default)
            .ReturnsForAnyArgs(new EmailContent("Betreff", "<p/>"));
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(true, false));
        return new RegistrationsController(db, config, outbox, templates, Substitute.For<IFileStorageService>(), emailConfig,
            Permissions(allowed), Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    static Task<IActionResult> Pay(AppDbContext db, Guid reg, decimal amount, Guid? operation, IEmailOutboxService? outbox = null, bool allowed = true) =>
        Controller(db, outbox, allowed).RecordPayment("testcon", reg, new RecordPaymentRequest(amount, OperationId: operation), default);

    static JsonElement Body(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    static int Mails(IEmailOutboxService outbox) => outbox.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IEmailOutboxService.QueueAsync));

    static async Task<bool> BookedAsync(AppDbContext db, Guid operation) =>
        Body(await new PaymentsController(db, Permissions()).Operation(operation, default)).GetProperty("booked").GetBoolean();

    [Fact]
    public async Task Repeated_operation_books_and_mails_only_once()
    {
        await using var db = Memory();
        var (a, _) = await SeedAsync(db);
        var outbox = Substitute.For<IEmailOutboxService>();

        Assert.False(await BookedAsync(db, Operation));
        Assert.False(Body(await Pay(db, a, 100, Operation, outbox)).GetProperty("duplicate").GetBoolean());
        var again = Body(Assert.IsType<OkObjectResult>(await Pay(db, a, 100, Operation, outbox)));

        Assert.True(again.GetProperty("duplicate").GetBoolean());
        Assert.Equal("Paid", again.GetProperty("status").GetString());
        Assert.Equal(100, again.GetProperty("paidAmount").GetDecimal());
        Assert.Equal(0, again.GetProperty("outstanding").GetDecimal());
        Assert.Equal(100, (await db.Registrations.SingleAsync(r => r.Id == a)).PaidAmount);
        Assert.Equal(1, Mails(outbox));
        Assert.True(await BookedAsync(db, Operation));
    }

    [Fact]
    public async Task Known_operation_with_other_registration_or_amount_is_rejected()
    {
        await using var db = Memory();
        var (a, b) = await SeedAsync(db);
        await Pay(db, a, 40, Operation);

        foreach (var result in new[] { await Pay(db, a, 41, Operation), await Pay(db, a, -40, Operation), await Pay(db, b, 40, Operation) })
            Assert.Equal("operation_mismatch", Body(Assert.IsType<ConflictObjectResult>(result)).GetProperty("code").GetString());

        Assert.Equal(40, (await db.Registrations.SingleAsync(r => r.Id == a)).PaidAmount);
        Assert.Null((await db.Registrations.SingleAsync(r => r.Id == b)).PaidAmount);
    }

    [Fact]
    public async Task Without_operation_every_call_books_as_before()
    {
        await using var db = Memory();
        var (a, _) = await SeedAsync(db);
        await Pay(db, a, 30, null);
        Assert.Equal(60, Body(await Pay(db, a, 30, null)).GetProperty("paidAmount").GetDecimal());
        Assert.Empty(db.PaymentOperations);
        Assert.IsType<BadRequestObjectResult>(await Pay(db, a, 30, Guid.Empty));
    }

    [Fact]
    public async Task Reversal_uses_its_own_operation()
    {
        await using var db = Memory();
        var (a, _) = await SeedAsync(db);
        var reversal = Guid.NewGuid();
        await Pay(db, a, 100, Operation);
        Assert.Equal("Confirmed", Body(await Pay(db, a, -100, reversal)).GetProperty("status").GetString());
        Assert.True(Body(await Pay(db, a, -100, reversal)).GetProperty("duplicate").GetBoolean());
        Assert.Equal(0, (await db.Registrations.SingleAsync(r => r.Id == a)).PaidAmount);
    }

    [Fact]
    public async Task Without_permission_nothing_is_booked_or_revealed()
    {
        await using var db = Memory();
        var (a, _) = await SeedAsync(db);
        Assert.IsType<ForbidResult>(await Pay(db, a, 50, Operation, allowed: false));
        Assert.Empty(db.PaymentOperations);

        await Pay(db, a, 50, Operation);
        Assert.IsType<ForbidResult>(await Pay(db, a, 50, Operation, allowed: false));
        var noRights = new PaymentsController(db, Permissions(false));
        Assert.IsType<ForbidResult>(await noRights.Operation(Operation, default));
        Assert.False(Body(await noRights.Operation(Guid.NewGuid(), default)).GetProperty("booked").GetBoolean());
    }

    [Fact]
    public async Task Deleted_registration_takes_no_new_payment_but_still_knows_the_old_one()
    {
        await using var db = Memory();
        var (a, _) = await SeedAsync(db);
        await Pay(db, a, 50, Operation);
        (await db.Registrations.SingleAsync(r => r.Id == a)).IsDeleted = true;
        await db.SaveChangesAsync();

        Assert.True(Body(await Pay(db, a, 50, Operation)).GetProperty("duplicate").GetBoolean());
        Assert.IsType<NotFoundResult>(await Pay(db, a, 50, Guid.NewGuid()));
        Assert.True(await BookedAsync(db, Operation));
    }

    [Fact]
    public async Task Personal_data_export_lists_recorded_payments()
    {
        await using var db = Memory();
        var (a, _) = await SeedAsync(db);
        await Pay(db, a, 12.34m, Operation);
        var json = await PersonalDataExport.BuildJsonAsync(db, "anna@example.com", "https://example.com", DateTime.UtcNow, default);
        var recorded = JsonDocument.Parse(json).RootElement.GetProperty("registrations")[0].GetProperty("payment").GetProperty("recorded");
        Assert.Equal(12.34m, Assert.Single(recorded.EnumerateArray()).GetProperty("amount").GetDecimal());
        Assert.DoesNotContain(Operation.ToString(), json);
    }

    // ── Gleichzeitige Anfragen (echte Postgres) ──────────────────────────────

    [PostgresFact]
    public async Task Parallel_requests_with_the_same_operation_book_once()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        Guid a;
        await using (var db = test.Open()) (a, _) = await SeedAsync(db);
        var outbox = Substitute.For<IEmailOutboxService>();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = test.Open();
            return Body(Assert.IsType<OkObjectResult>(await Pay(db, a, 60, Operation, outbox))).GetProperty("duplicate").GetBoolean();
        }));

        Assert.Equal(1, results.Count(duplicate => !duplicate));
        Assert.Equal(1, Mails(outbox));
        await using var check = test.Open();
        Assert.Equal(60, (await check.Registrations.SingleAsync(r => r.Id == a)).PaidAmount);
        Assert.Equal(60, (await check.PaymentOperations.SingleAsync()).Amount);
    }

    [PostgresFact]
    public async Task Parallel_different_payments_add_up()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        Guid a;
        await using (var db = test.Open()) (a, _) = await SeedAsync(db);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async i =>
        {
            await using var db = test.Open();
            // Mit und ohne Kennung gemischt
            Assert.IsType<OkObjectResult>(await Pay(db, a, 3, i % 2 == 0 ? Guid.NewGuid() : null));
        }));

        await using var check = test.Open();
        Assert.Equal(60, (await check.Registrations.SingleAsync(r => r.Id == a)).PaidAmount);
        Assert.Equal(10, await check.PaymentOperations.CountAsync());
    }

    [PostgresFact]
    public async Task Parallel_requests_for_different_registrations_book_one_and_reject_the_other()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        Guid a, b;
        await using (var db = test.Open()) (a, b) = await SeedAsync(db);

        for (var round = 0; round < 10; round++)
        {
            var operation = Guid.NewGuid();
            var results = await Task.WhenAll(new[] { a, b }.Select(async reg =>
            {
                await using var db = test.Open();
                return await Pay(db, reg, 5, operation);
            }));
            Assert.Single(results.OfType<OkObjectResult>());
            Assert.Equal("operation_mismatch", Body(Assert.Single(results.OfType<ConflictObjectResult>())).GetProperty("code").GetString());
        }

        await using var check = test.Open();
        Assert.Equal(50, await check.Registrations.SumAsync(r => r.PaidAmount ?? 0));
    }

    [PostgresFact]
    public async Task Deleting_the_event_is_not_blocked_and_the_operation_stays_known()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        await using var db = test.Open();
        var (a, _) = await SeedAsync(db);
        await Pay(db, a, 60, Operation);
        db.ChangeTracker.Clear();

        db.Events.Remove(await db.Events.SingleAsync());
        await db.SaveChangesAsync();

        Assert.Empty(db.Registrations);
        Assert.True(await BookedAsync(db, Operation));
    }
}
