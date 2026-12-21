using LarpArt.Api.Services;
using Xunit;

namespace LarpArt.Tests;

public class PasswordResetMailTests
{
    // Lookalikes, die je nach Laufzeit/ICU-Version von einer Unicode-Normalisierung
    // (Identity: Normalize().ToUpperInvariant()) auf die echte Adresse abgebildet werden könnten:
    // punktloses "ı" (U+0131), langes "ſ" (U+017F), Kelvin-Zeichen "K" (U+212A).
    [Theory]
    [InlineData("admin@gmaıl.com", "admin@gmail.com")]
    [InlineData("ſupport@example.org", "support@example.org")]
    [InlineData("Kim@example.org", "kim@example.org")]
    public void MatchesStoredEmail_RejectsUnicodeLookalike(string provided, string stored)
    {
        Assert.False(PasswordResetMail.MatchesStoredEmail(provided, stored));
    }

    [Theory]
    [InlineData("admin@gmail.com")]
    [InlineData("  Admin@GMAIL.com ")]
    public void MatchesStoredEmail_AcceptsSameAddressIgnoringCaseAndWhitespace(string provided)
    {
        Assert.True(PasswordResetMail.MatchesStoredEmail(provided, "admin@gmail.com"));
    }

    [Theory]
    [InlineData(null, "admin@gmail.com")]
    [InlineData("", "admin@gmail.com")]
    [InlineData("admin@gmail.com", null)]
    public void MatchesStoredEmail_RejectsMissingValues(string? provided, string? stored)
    {
        Assert.False(PasswordResetMail.MatchesStoredEmail(provided, stored));
    }

    [Theory]
    [InlineData("anna@gmail.com", "anna@googlemail.com")]
    [InlineData("anna@googlemail.com", "anna@gmail.com")]
    [InlineData("Anna@GMAIL.com", "Anna@googlemail.com")]
    public void AlternateGmailAddress_SwitchesBetweenBothSpellings(string email, string expected)
    {
        Assert.Equal(expected, PasswordResetMail.AlternateGmailAddress(email));
    }

    [Theory]
    [InlineData("anna@example.org")]
    [InlineData("anna@notgmail.com")]
    [InlineData("anna@gmail.com.example.org")]
    [InlineData("anna@gmaıl.com")]
    [InlineData("gmail.com")]
    public void AlternateGmailAddress_LeavesOtherAddressesAlone(string email)
    {
        Assert.Null(PasswordResetMail.AlternateGmailAddress(email));
    }

    [Fact]
    public void BuildResetLink_UsesStoredEmailAndEncodesParameters()
    {
        var link = PasswordResetMail.BuildResetLink("https://example.org/", "admin@gmail.com", "a+b/c=");

        Assert.Equal("https://example.org/reset-password?email=admin%40gmail.com&token=a%2Bb%2Fc%3D", link);
    }
}
