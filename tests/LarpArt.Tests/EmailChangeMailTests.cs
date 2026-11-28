using LarpArt.Api.Services;
using Xunit;

namespace LarpArt.Tests;

public class EmailChangeMailTests
{
    [Fact]
    public void BuildConfirmLink_EncodesParameters()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var link = EmailChangeMail.BuildConfirmLink("https://example.org/", id, "neu+x@example.org", "a+b/c=");

        Assert.Equal("https://example.org/confirm-email-change?userId=11111111-2222-3333-4444-555555555555"
            + "&email=neu%2Bx%40example.org&token=a%2Bb%2Fc%3D", link);
    }

    [Fact]
    public void BuildConfirmHtml_EscapesFirstName()
    {
        var html = EmailChangeMail.BuildConfirmHtml("<a href=\"https://evil\">Klick</a>", "https://example.org/x");

        Assert.DoesNotContain("<a href=\"https://evil\"", html);
        Assert.Contains("&lt;a href=", html);
    }

    [Fact]
    public void BuildNoticeHtml_MasksNewAddressAndEscapesName()
    {
        var html = EmailChangeMail.BuildNoticeHtml("<b>Eve</b>", "angreifer@example.org");

        Assert.DoesNotContain("angreifer@", html);
        Assert.Contains("a***@example.org", html);
        Assert.DoesNotContain("<b>Eve</b>", html);
    }

    [Theory]
    [InlineData("anna@example.org", "a***@example.org")]
    [InlineData("x@y.de", "x***@y.de")]
    [InlineData("kaputt", "***")]
    [InlineData("@example.org", "***")]
    public void Mask_KeepsFirstCharAndDomain(string email, string expected)
    {
        Assert.Equal(expected, EmailChangeMail.Mask(email));
    }
}
