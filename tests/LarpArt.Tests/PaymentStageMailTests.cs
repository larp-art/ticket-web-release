using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Services;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Zahlungsaufforderung bei Preisstufen: aktueller Preis in der Buchung, darunter die Staffel der gebuchten Ticketart.</summary>
public class PaymentStageMailTests
{
    static readonly DateOnly Today = new(2026, 11, 23);

    static (Event ev, EventParticipantCategory player, Registration reg) Setup()
    {
        var player = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "Spieler", Price = 80 };
        var npc = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "NSC", Price = 30 };
        var ev = new Event { Id = Guid.NewGuid(), Title = "Con", PaymentPolicy = PaymentPolicies.Stages };
        ev.ParticipantCategories.Add(player);
        ev.ParticipantCategories.Add(npc);
        var past = new PriceStage { EndsOn = Today.AddDays(-5), Label = "Super-Früh", Prices = { [player.Id] = 50 } };
        var early = new PriceStage { EndsOn = Today.AddDays(5), Label = "Frühbucher", Prices = { [player.Id] = 60, [npc.Id] = 25 } };
        var mid = new PriceStage { EndsOn = Today.AddDays(40), Prices = { [player.Id] = 70 } };
        ev.PriceStagesJson = PriceStages.ToJson([past, early, mid]);
        var reg = new Registration { Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = player.Id };
        return (ev, player, reg);
    }

    [Fact]
    public void ForMail_lists_stages_from_today_with_current_marked_and_regular_price_after()
    {
        var (ev, _, reg) = Setup();
        var info = PriceStages.ForMail(reg, ev, Today);

        Assert.NotNull(info);
        Assert.Equal("Spieler", info!.CategoryName);
        Assert.Collection(info.Lines,
            l => { Assert.Equal("Frühbucher", l.Label); Assert.Equal(60, l.Price); Assert.True(l.Current); },
            l => { Assert.Null(l.Label); Assert.Equal(70, l.Price); Assert.False(l.Current); },
            l => { Assert.Null(l.Until); Assert.Equal(80, l.Price); Assert.False(l.Current); });
    }

    [Fact]
    public void ForMail_is_empty_when_price_is_locked_or_event_has_no_stages()
    {
        var (ev, _, reg) = Setup();
        reg.StagePriceLocked = 60;
        Assert.Null(PriceStages.ForMail(reg, ev, Today));

        var (ev2, _, reg2) = Setup();
        ev2.PaymentPolicy = PaymentPolicies.Deadline;
        Assert.Null(PriceStages.ForMail(reg2, ev2, Today));
    }

    [Fact]
    public void After_last_stage_only_regular_price_is_current()
    {
        var (ev, _, reg) = Setup();
        var info = PriceStages.ForMail(reg, ev, Today.AddDays(60))!;
        var line = Assert.Single(info.Lines);
        Assert.True(line.Current);
        Assert.Equal(80, line.Price);
    }

    [Fact]
    public void Payment_request_shows_stage_box_below_booking()
    {
        var (ev, _, reg) = Setup();
        var payment = new PaymentRequestData("Zahlungsaufforderung", "", "Org e.V.", "DE12345678901234567890", "COBADEFFXXX", null, null, 14, null);
        var html = new EmailTemplateService().PaymentRequest("Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Spieler (Frühbucher, bei Zahlung bis 28.11.2026)", 60m)], payment,
            priceStages: PriceStages.ForMail(reg, ev, Today)).HtmlBody;

        Assert.Contains("data-price-stages", html);
        Assert.Contains("Preisstaffel für Spieler", html);
        Assert.Contains("Frühbucher", html);
        Assert.Contains("← aktuell", html);
        Assert.Contains("danach", html);
        Assert.Contains("80,00", html);
        Assert.True(html.IndexOf("Deine Buchung", StringComparison.Ordinal) < html.IndexOf("Preisstaffel für", StringComparison.Ordinal));
        Assert.True(html.IndexOf("Preisstaffel für", StringComparison.Ordinal) < html.IndexOf("Zahlungshinweis", StringComparison.Ordinal));
    }

    [Fact]
    public void Payment_request_without_stages_has_no_stage_box()
    {
        var payment = new PaymentRequestData("Zahlungsaufforderung", "", "Org e.V.", "DE12345678901234567890", "COBADEFFXXX", null, null, 14, null);
        var html = new EmailTemplateService().PaymentRequest("Con", "Max", "Müller", "CODE", "https://example.com",
            [new PriceItem("Spieler", 80m)], payment).HtmlBody;
        Assert.DoesNotContain("data-price-stages", html);
    }
}
