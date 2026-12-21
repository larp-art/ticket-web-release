using LarpArt.Api.Services;
using Xunit;

namespace LarpArt.Tests;

public class AgeRulesTests
{
    static readonly DateOnly Today = new(2026, 11, 16);

    [Theory]
    [InlineData("2009-05-01", "2027-05-01", 18)] // Geburtstag am ersten Veranstaltungstag zählt
    [InlineData("2009-05-02", "2027-05-01", 17)]
    [InlineData("2008-02-29", "2026-02-28", 17)] // 29. Februar: erst ab 1. März 18 in Nicht-Schaltjahren
    [InlineData("2008-02-29", "2026-03-01", 18)]
    public void AgeOn_counts_completed_years(string birth, string day, int expected) =>
        Assert.Equal(expected, AgeRules.AgeOn(DateOnly.Parse(birth), DateOnly.Parse(day)));

    [Fact]
    public void Event_day_is_the_stored_wall_date()
    {
        // StartDate ist deutsche Ortszeit, nur als UTC markiert: 23:30 am 01.05. bleibt der 01.05.
        Assert.Equal(new DateOnly(2027, 5, 1), AgeRules.EventDay(new DateTime(2027, 5, 1, 23, 30, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Too_young_is_rejected_old_enough_passes()
    {
        var start = new DateTime(2027, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        Assert.Contains("Mindestalter von 18", AgeRules.Check(new DateTime(2009, 5, 2), start, 18, Today));
        Assert.Null(AgeRules.Check(new DateTime(2009, 5, 1), start, 18, Today));
    }

    [Fact]
    public void Min_age_zero_only_checks_plausibility()
    {
        var start = new DateTime(2027, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        Assert.Null(AgeRules.Check(new DateTime(2020, 1, 1), start, 0, Today));
        Assert.Contains("gültiges Geburtsdatum", AgeRules.Check(new DateTime(2027, 1, 1), start, 0, Today));
        Assert.Contains("gültiges Geburtsdatum", AgeRules.Check(new DateTime(1890, 1, 1), start, 0, Today));
    }
}
