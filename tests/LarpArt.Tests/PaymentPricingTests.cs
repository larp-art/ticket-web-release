using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using Xunit;

namespace LarpArt.Tests;

// Rabattoptionen (Betrag je Ticketart, mehrere addiert, Konto/Rolle) und Spätzahlerzuschlag im Preis.
public class PaymentPricingTests
{
    private static (Event ev, EventParticipantCategory a, EventParticipantCategory b) Sample()
    {
        var a = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "SC", Price = 100m };
        var b = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "NSC", Price = 40m };
        var ev = new Event { Id = Guid.NewGuid(), Title = "Con" };
        ev.ParticipantCategories.Add(a);
        ev.ParticipantCategories.Add(b);
        return (ev, a, b);
    }

    private static Dictionary<Guid, decimal> Amounts(params (Guid id, decimal amount)[] rows) => rows.ToDictionary(r => r.id, r => r.amount);

    [Fact]
    public void Discount_for_all_uses_the_option_amount()
    {
        var (_, a, _) = Sample();
        var option = new EventDiscountOption { Label = "Verein", Amount = 5m };
        Assert.Equal(5m, DiscountRules.AmountFor(option, a.Id));
        Assert.Null(DiscountRules.AmountFor(new EventDiscountOption { Amount = 0m }, a.Id));
    }

    [Fact]
    public void Discount_per_category_uses_the_category_amount()
    {
        var (_, a, b) = Sample();
        var option = new EventDiscountOption
        {
            Label = "Verein", Amount = 5m, PerCategory = true,
            CategoryAmountsJson = System.Text.Json.JsonSerializer.Serialize(Amounts((a.Id, 15m))),
        };
        Assert.Equal(15m, DiscountRules.AmountFor(option, a.Id));
        Assert.Null(DiscountRules.AmountFor(option, b.Id));   // für NSC nicht angeboten
    }

    [Fact]
    public void Several_discounts_add_up_and_are_capped_at_the_price()
    {
        var (ev, a, _) = Sample();
        var reg = new Registration { ParticipantCategoryId = a.Id };
        RegistrationPricing.SyncDiscountTotal(reg, [
            new RegistrationDiscount { Label = "Verein", Amount = 15m },
            new RegistrationDiscount { Label = "Helfer", Amount = 20m },
        ]);
        Assert.Equal(35m, reg.DiscountAmount);
        Assert.Equal("Verein, Helfer", reg.DiscountLabel);
        var items = RegistrationPricing.BuildPriceItems(reg, ev);
        Assert.Equal(65m, items.Sum(i => i.Price));
        Assert.Equal("Rabatt: Verein, Helfer", items[^1].Name);

        RegistrationPricing.SyncDiscountTotal(reg, [new RegistrationDiscount { Label = "Riesig", Amount = 500m }]);
        Assert.Equal(0m, RegistrationPricing.BuildPriceItems(reg, ev).Sum(i => i.Price));

        RegistrationPricing.SyncDiscountTotal(reg, []);
        Assert.Null(reg.DiscountAmount);
        Assert.Null(reg.DiscountLabel);
    }

    [Fact]
    public void Login_and_role_restrictions()
    {
        var open = new EventDiscountOption { Amount = 5m };
        var login = new EventDiscountOption { Amount = 5m, RequiresLogin = true };
        var member = new EventDiscountOption { Amount = 5m, AllowedRolesJson = "[\"Vereinsmitglied\",\"Orga\"]" };
        var anonymous = DiscountRules.Account.Anonymous;
        var plain = new DiscountRules.Account(true, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var withRole = new DiscountRules.Account(true, new HashSet<string>(["vereinsmitglied"], StringComparer.OrdinalIgnoreCase));

        Assert.Null(DiscountRules.Restriction(open, anonymous));
        Assert.Equal(DiscountRules.NeedsLogin, DiscountRules.Restriction(login, anonymous));
        Assert.Null(DiscountRules.Restriction(login, plain));
        Assert.Equal(DiscountRules.NeedsLogin, DiscountRules.Restriction(member, anonymous));
        Assert.Equal(DiscountRules.MissingRole, DiscountRules.Restriction(member, plain));
        Assert.Null(DiscountRules.Restriction(member, withRole));
    }

    [Fact]
    public void Late_fee_is_a_price_line_and_not_discounted()
    {
        var (ev, a, _) = Sample();
        var reg = new Registration { ParticipantCategoryId = a.Id, DiscountAmount = 200m, LateFeeAmount = 10m };
        var items = RegistrationPricing.BuildPriceItems(reg, ev);
        Assert.Equal(10m, items.Sum(i => i.Price));   // Rabatt deckelt auf 100 €, der Zuschlag bleibt
        Assert.Equal("Spätzahlerzuschlag", items[^1].Name);
    }

    [Fact]
    public void Status_change_clears_the_invalid_mark()
    {
        var reg = new Registration { Status = "Cancelled", InvalidatedAt = DateTime.UtcNow, InvalidReason = "offen" };
        reg.UpdateStatus("Confirmed");
        Assert.Null(reg.InvalidatedAt);
        Assert.Null(reg.InvalidReason);
    }
}
