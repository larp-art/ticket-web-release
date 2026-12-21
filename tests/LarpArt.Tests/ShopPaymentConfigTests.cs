using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LarpArt.Tests;

// Bankverbindung für Addons (Shop:Kontoinhaber/Iban/Bic/Bank): folgt dem Standard-Zahlungsempfänger ohne Neustart
public class ShopPaymentConfigTests
{
    const string Initial = "Umgebung|DE00|UMGEBUNG|Umgebungsbank";

    static AppDbContext Memory() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    sealed class Setup
    {
        // Zwei Quellen wie im Betrieb (Datei und Umgebung)
        readonly ConfigurationManager config = new();
        public ShopPaymentConfig Payment { get; }
        public PaymentRecipientsController Controller { get; }

        public Setup(AppDbContext db, bool withInitial = true)
        {
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["Shop:Bank"] = withInitial ? "Aus der Datei" : null });
            if (withInitial)
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Shop:Kontoinhaber"] = "Umgebung", ["Shop:Iban"] = "DE00", ["Shop:Bic"] = "UMGEBUNG", ["Shop:Bank"] = "Umgebungsbank",
                });
            Payment = new ShopPaymentConfig(config);
            Controller = new PaymentRecipientsController(db, Payment);
        }

        public string Current => string.Join("|", config["Shop:Kontoinhaber"], config["Shop:Iban"], config["Shop:Bic"], config["Shop:Bank"]);

        public async Task<Guid> CreateAsync(string name, string? iban, string? bic = null, string? bank = null) =>
            Assert.IsType<PaymentRecipient>(Assert.IsType<ObjectResult>(
                await Controller.Create(new PaymentRecipientRequest(name, name, iban, bic, bank), default)).Value).Id;
    }

    [Fact]
    public async Task First_recipient_becomes_default_and_applies_at_once_others_do_not()
    {
        await using var db = Memory();
        var s = new Setup(db);
        await s.Payment.ApplyAsync(db);
        Assert.Equal(Initial, s.Current);

        await s.CreateAsync("Verein", "DE11", "VEREINXX", "Vereinsbank");
        Assert.Equal("Verein|DE11|VEREINXX|Vereinsbank", s.Current);
        await s.CreateAsync("Andere", "DE22", "ANDERE", "Andere Bank");
        Assert.Equal("Verein|DE11|VEREINXX|Vereinsbank", s.Current);
    }

    [Fact]
    public async Task Editing_the_default_applies_at_once_and_empty_fields_become_empty()
    {
        await using var db = Memory();
        var s = new Setup(db);
        var id = await s.CreateAsync("Verein", "DE11", "VEREINXX", "Vereinsbank");

        await s.Controller.Update(id, new PaymentRecipientRequest("Verein", "Neu e. V.", "DE33", null, " "), default);

        // Weder die alten Werte noch die aus der Umgebung: Sie gehören zu einem anderen Konto
        Assert.Equal("Neu e. V.|DE33||", s.Current);
        // Ein Neustart ergibt dasselbe
        var restarted = new Setup(db);
        await restarted.Payment.ApplyAsync(db);
        Assert.Equal(s.Current, restarted.Current);
    }

    [Fact]
    public async Task Changing_or_removing_the_default_applies_at_once()
    {
        await using var db = Memory();
        var s = new Setup(db);
        await s.CreateAsync("Verein", "DE11", "VEREINXX", "Vereinsbank");
        var other = await s.CreateAsync("Andere", "DE22");

        await s.Controller.SetDefault(new SetDefaultPaymentRecipientRequest(other), default);
        Assert.Equal("Andere|DE22||", s.Current);
        await s.Controller.SetDefault(new SetDefaultPaymentRecipientRequest(null), default);
        Assert.Equal(Initial, s.Current);
    }

    [Fact]
    public async Task Without_initial_values_removing_the_default_leaves_no_account()
    {
        await using var db = Memory();
        var s = new Setup(db, withInitial: false);
        await s.CreateAsync("Verein", "DE11", "VEREINXX", "Vereinsbank");
        await s.Controller.SetDefault(new SetDefaultPaymentRecipientRequest(null), default);
        Assert.Equal("|||", s.Current);
    }

    [Fact]
    public async Task Default_without_iban_does_not_replace_the_initial_values()
    {
        await using var db = Memory();
        var s = new Setup(db);
        await s.CreateAsync("Unvollstaendig", null);
        Assert.Equal(Initial, s.Current);
    }

    [PostgresFact]
    public async Task Deleting_the_default_restores_the_initial_values()
    {
        await using var test = await PostgresTestDb.CreateAsync();
        await using var db = test.Open();
        var s = new Setup(db);
        var id = await s.CreateAsync("Verein", "DE11", "VEREINXX", "Vereinsbank");
        Assert.IsType<NoContentResult>(await s.Controller.Delete(id, default));
        Assert.Equal(Initial, s.Current);
    }
}
