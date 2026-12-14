using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using Xunit;

namespace LarpArt.Tests;

// Zahlungsziel: drei Optionen, überall dieselbe Berechnung.
public class PaymentDueTests
{
    private static DateTime D(int month, int day) => new(2027, month, day, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = new(2027, 7, 18, 23, 30, 0, DateTimeKind.Utc);
    private const string Days = PaymentDeadlineModes.Days, Date = PaymentDeadlineModes.Date, Both = PaymentDeadlineModes.Both;

    [Fact]
    public void Days_registration_plus_days()
    {
        var due = PaymentDue.Compute(D(5, 1), Days, 14, null, Start);
        Assert.Equal(D(5, 15), due.Goal);
        Assert.Null(due.FixedDeadline);
        Assert.Equal(D(5, 15), due.Effective);
    }

    [Fact]
    public void Days_ignores_a_stored_date() =>
        Assert.Equal(new PaymentDueDates(D(5, 15), null), PaymentDue.Compute(D(5, 1), Days, 14, D(5, 2), Start));

    [Fact]
    public void Days_seven_days_before_event_must_pay_before_it() =>
        Assert.Equal(D(7, 17), PaymentDue.Compute(D(7, 11), Days, 14, null, Start).Goal);

    [Fact]
    public void Days_after_event_start_pays_immediately() =>
        Assert.Equal(D(7, 19), PaymentDue.Compute(D(7, 19), Days, 14, null, Start).Goal);

    [Fact]
    public void Days_without_any_days_has_no_deadline() =>
        Assert.Null(PaymentDue.Compute(D(5, 1), Days, null, null, Start).Effective);

    [Fact]
    public void Date_is_the_fixed_deadline_and_ignores_days()
    {
        var due = PaymentDue.Compute(D(5, 1), Date, 14, D(7, 1), Start);
        Assert.Null(due.Goal);
        Assert.Equal(D(7, 1), due.FixedDeadline);
        Assert.Equal(D(7, 1), due.Effective);
    }

    [Fact]
    public void Date_after_the_deadline_pays_immediately() =>
        Assert.Equal(new PaymentDueDates(null, D(7, 5)), PaymentDue.Compute(D(7, 5), Date, null, D(7, 1), Start));

    [Fact]
    public void Date_after_event_start_is_respected() =>
        Assert.Equal(D(7, 25), PaymentDue.Compute(D(7, 15), Date, null, D(7, 25), Start).Effective);

    [Fact]
    public void Both_shows_only_goal_by_default_when_goal_is_earlier()
    {
        var due = PaymentDue.Compute(D(5, 1), Both, 14, D(7, 1), Start);
        Assert.Equal(D(5, 15), due.Goal);
        Assert.Null(due.FixedDeadline);
        Assert.Equal(D(5, 15), due.Effective);
    }

    [Fact]
    public void Both_shows_goal_and_deadline_when_asked_to_always_show()
    {
        var due = PaymentDue.Compute(D(5, 1), Both, 14, D(7, 1), Start, alwaysShowDate: true);
        Assert.Equal(D(5, 15), due.Goal);
        Assert.Equal(D(7, 1), due.FixedDeadline);
        Assert.Equal(D(5, 15), due.Effective);
    }

    [Fact]
    public void Both_omits_goal_when_deadline_is_earlier() =>
        Assert.Equal(new PaymentDueDates(null, D(7, 1)), PaymentDue.Compute(D(6, 25), Both, 14, D(7, 1), Start));

    [Fact]
    public void Both_omits_goal_when_dates_are_equal() =>
        Assert.Equal(new PaymentDueDates(null, D(7, 1)), PaymentDue.Compute(D(6, 17), Both, 14, D(7, 1), Start));

    [Fact]
    public void Both_after_the_deadline_pays_immediately() =>
        Assert.Equal(new PaymentDueDates(null, D(7, 5)), PaymentDue.Compute(D(7, 5), Both, 14, D(7, 1), Start));

    [Fact]
    public void Without_event_only_template_days_count() =>
        Assert.Equal(D(8, 14), PaymentDue.Compute(D(7, 31), null, 14, null, null).Effective);

    [Fact]
    public void Event_days_override_template_days()
    {
        var ev = new Event { StartDate = Start, PaymentDeadlineDays = 7 };
        Assert.Equal(D(5, 8), PaymentDue.ForEvent(ev, D(5, 1), 14).Effective);
        ev.PaymentDeadlineDays = null;
        Assert.Equal(D(5, 15), PaymentDue.ForEvent(ev, D(5, 1), 14).Effective);
    }

    // ---- Spätzahlerzuschlag ----
    private static (Event ev, EventParticipantCategory cat) FeeEvent(string trigger = LateFees.AfterDue, string mode = Days, DateTime? date = null, bool perCategory = false)
    {
        var cat = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "SC", LateFeeAmount = 3m };
        var ev = new Event
        {
            StartDate = Start, PaymentDeadlineMode = mode, PaymentDeadlineDate = date,
            LateFeeEnabled = true, LateFeeTrigger = trigger, LateFeePerCategory = perCategory, LateFeeAmount = 5m,
        };
        ev.ParticipantCategories.Add(cat);
        return (ev, cat);
    }

    [Fact]
    public void Late_fee_off_means_nothing_due()
    {
        var (ev, cat) = FeeEvent();
        ev.LateFeeEnabled = false;
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 18)));
    }

    [Fact]
    public void Late_fee_without_amount_means_nothing_due()
    {
        var (ev, cat) = FeeEvent();
        ev.LateFeeAmount = null;
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 18)));
    }

    [Fact]
    public void Trigger_after_goal()
    {
        var (ev, cat) = FeeEvent();
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(5, 15)));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(5, 1), 14, D(5, 16)));
    }

    [Fact]
    public void Trigger_after_latest_payment_date_ignores_the_goal()
    {
        var (ev, cat) = FeeEvent(LateFees.AfterDeadline, Both, D(7, 1));
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(5, 16)));
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 1)));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 2)));
    }

    [Fact]
    public void Trigger_after_latest_payment_date_applies_on_the_day_of_a_late_registration()
    {
        var (ev, cat) = FeeEvent(LateFees.AfterDeadline, Date, D(7, 1));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(7, 5), 14, D(7, 5)));
        Assert.Null(LateFees.DueAmount(ev, cat, D(7, 1), 14, D(7, 1)));
    }

    [Theory]
    [InlineData(Date)]
    [InlineData(Both)]
    public void Trigger_after_goal_applies_on_the_day_of_a_late_registration(string mode)
    {
        var (ev, cat) = FeeEvent(LateFees.AfterDue, mode, D(7, 1));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(7, 5), 14, D(7, 5)));
        // Am letzten Tag angemeldet ist nicht zu spät: fällig an diesem Tag, Zuschlag ab dem Folgetag.
        Assert.Null(LateFees.DueAmount(ev, cat, D(7, 1), 14, D(7, 1)));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(7, 1), 14, D(7, 2)));
    }

    [Fact]
    public void Trigger_after_goal_without_date_counts_the_day_before_the_event_as_limit()
    {
        var (ev, cat) = FeeEvent();
        Assert.Null(LateFees.DueAmount(ev, cat, D(7, 17), 14, D(7, 17)));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(7, 17), 14, D(7, 18)));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(7, 18), 14, D(7, 18)));
    }

    [Fact]
    public void Trigger_after_latest_payment_date_needs_a_date_mode()
    {
        var (ev, cat) = FeeEvent(LateFees.AfterDeadline, Days, D(7, 1));
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 18)));
    }

    [Fact]
    public void Trigger_event_start_ignores_goal_and_date()
    {
        var (ev, cat) = FeeEvent(LateFees.AtEventStart, Both, D(7, 1));
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 17)));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 18)));
    }

    [Fact]
    public void Late_fee_per_category_uses_the_category_amount()
    {
        var (ev, cat) = FeeEvent(perCategory: true);
        Assert.Equal(3m, LateFees.DueAmount(ev, cat, D(5, 1), 14, D(5, 16)));
        cat.LateFeeAmount = null;
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 1), 14, D(5, 16)));
    }

    // Zahlungsfrist erst ab Bestätigung oder Zahlungsaufforderung von Hand (Registration.PaymentPeriodStartedAt)
    [Fact]
    public void No_payment_period_means_no_late_fee_for_any_trigger()
    {
        foreach (var trigger in new[] { LateFees.AfterDue, LateFees.AfterDeadline, LateFees.AtEventStart })
        {
            var (ev, cat) = FeeEvent(trigger: trigger, mode: Both, date: D(6, 1));
            Assert.Null(LateFees.DueAmount(ev, cat, null, 14, D(7, 18)));
            Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(5, 1), 14, D(7, 18)));
        }
    }

    [Fact]
    public void Goal_counts_from_payment_period_start_not_registration()
    {
        // Angemeldet am 1.5., bestätigt am 20.5.: Ziel 3.6., am 1.6. also noch nicht im Verzug
        var (ev, cat) = FeeEvent();
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 20), 14, D(6, 1)));
        Assert.Null(LateFees.DueAmount(ev, cat, D(5, 20), 14, D(6, 3)));
        Assert.Equal(5m, LateFees.DueAmount(ev, cat, D(5, 20), 14, D(6, 4)));
    }

    [Theory]
    [InlineData("Confirmed", true)]
    [InlineData("PartialPayment", true)]
    [InlineData("Paid", true)]
    [InlineData("Pending", false)]
    [InlineData("Waitlisted", false)]
    [InlineData("Cancelled", false)]
    [InlineData("Transferred", false)]
    public void Status_change_starts_payment_period(string status, bool starts)
    {
        var reg = new Registration();
        reg.UpdateStatus(status);
        Assert.Equal(starts, reg.PaymentPeriodStartedAt != null);
    }

    [Fact]
    public void Payment_period_keeps_its_first_start()
    {
        var first = D(5, 20);
        var reg = new Registration { PaymentPeriodStartedAt = first };
        reg.StartPaymentPeriod();
        reg.UpdateStatus("Pending");
        reg.UpdateStatus("Confirmed");
        Assert.Equal(first, reg.PaymentPeriodStartedAt);
    }
}
