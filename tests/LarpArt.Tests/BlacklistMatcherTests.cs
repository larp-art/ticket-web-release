using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using Xunit;

namespace LarpArt.Tests;

// Blacklist: Treffer heißt nur "prüfen" — großzügig bei Schreibweisen, aber kein Treffer nur über den Nachnamen.
public class BlacklistMatcherTests
{
    private static readonly DateTime Birth = new(1990, 5, 3, 0, 0, 0, DateTimeKind.Utc);

    private static BlacklistEntry Entry(string first, string last, string? email = null, DateTime? birth = null) =>
        new() { FirstName = first, LastName = last, Email = BlacklistMatcher.NormalizeEmail(email), BirthDate = birth, Reason = "Test" };

    private static string? Kind(BlacklistEntry e, string first, string last, string email = "x@example.org", DateTime? birth = null) =>
        BlacklistMatcher.Match([e], first, last, email, birth ?? Birth)?.Kind;

    [Fact]
    public void Email_matches_regardless_of_name_and_case() =>
        Assert.Equal(BlacklistMatchKinds.Email, Kind(Entry("A", "B", "Max@Example.org"), "Ganz", "Anders", " max@example.ORG "));

    [Fact]
    public void Name_without_entry_birthdate_matches() =>
        Assert.Equal(BlacklistMatchKinds.Name, Kind(Entry("Max", "Mustermann"), "max", "MUSTERMANN"));

    [Fact]
    public void Umlauts_accents_hyphens_are_normalized() =>
        Assert.Equal(BlacklistMatchKinds.Name, Kind(Entry("Jürgen", "Müller-Lüdenscheidt"), "Juergen", "Mueller Luedenscheidt"));

    [Fact]
    public void Accents_are_removed() =>
        Assert.Equal(BlacklistMatchKinds.Name, Kind(Entry("René", "Côté"), "Rene", "Cote"));

    [Fact]
    public void Swapped_first_and_last_name_matches() =>
        Assert.Equal(BlacklistMatchKinds.Name, Kind(Entry("Max", "Mustermann"), "Mustermann", "Max"));

    [Fact]
    public void First_of_several_first_names_is_enough() =>
        Assert.Equal(BlacklistMatchKinds.Name, Kind(Entry("Max", "Mustermann"), "Max Peter", "Mustermann"));

    [Fact]
    public void Other_first_name_does_not_match() =>
        Assert.Null(Kind(Entry("Max", "Mustermann"), "Moritz", "Mustermann"));

    [Fact]
    public void Entry_birthdate_must_match_for_name_hit()
    {
        var e = Entry("Max", "Mustermann", birth: Birth);
        Assert.Equal(BlacklistMatchKinds.NameAndBirthDate, Kind(e, "Max", "Mustermann", birth: Birth.AddHours(13)));
        Assert.Null(Kind(e, "Max", "Mustermann", birth: Birth.AddDays(1)));
    }

    [Fact]
    public void Email_wins_over_name_hit_of_another_entry()
    {
        var byName = Entry("Max", "Mustermann");
        var byMail = Entry("Erika", "Muster", "max@example.org");
        var hit = BlacklistMatcher.Match([byName, byMail], "Max", "Mustermann", "max@example.org", Birth);
        Assert.Equal(byMail.Id, hit?.EntryId);
        Assert.Equal(BlacklistMatchKinds.Email, hit?.Kind);
    }

    [Fact]
    public void Empty_list_and_no_match_return_null()
    {
        Assert.Null(BlacklistMatcher.Match([], "Max", "Mustermann", "max@example.org", Birth));
        Assert.Null(Kind(Entry("Max", "Mustermann", "max@example.org"), "Erika", "Musterfrau", "erika@example.org"));
    }

    [Theory]
    [InlineData("", "Muster", "Grund", false)]
    [InlineData("Max", "Muster", "", false)]
    [InlineData("Max", "Muster", "Grund", true)]
    public void Validate_requires_name_and_reason(string first, string last, string reason, bool ok) =>
        Assert.Equal(ok, BlacklistController.Validate(new BlacklistEntryRequest { FirstName = first, LastName = last, Reason = reason }) == null);

    [Fact]
    public void Validate_rejects_bad_email_and_future_birthdate()
    {
        Assert.NotNull(BlacklistController.Validate(new() { FirstName = "Max", LastName = "M", Reason = "x", Email = "kein-at" }));
        Assert.NotNull(BlacklistController.Validate(new() { FirstName = "Max", LastName = "M", Reason = "x", BirthDate = DateTime.UtcNow.AddDays(2) }));
    }
}
