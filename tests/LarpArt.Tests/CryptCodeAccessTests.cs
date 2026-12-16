using System.Security.Claims;
using LarpArt.Api.Services;
using LarpArt.Application;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Zugangscode (Schlüssel zu "Meine Buchung"): Admin immer, sonst nur mit dem Recht "Zugangscode sehen" der Rollen-Matrix
public class CryptCodeAccessTests
{
    private static readonly ClaimsPrincipal User = new(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Registrar")], "test"));

    [Theory]
    [InlineData(true, false, true)]    // Admin
    [InlineData(false, true, true)]    // Rolle mit dem Recht
    [InlineData(false, false, false)]  // ohne Recht (z.B. Registrar, CheckIn, Plot-Team)
    public async Task AdminOrRight(bool isAdmin, bool hasRight, bool expected)
    {
        var permissions = Substitute.For<IPermissionService>();
        permissions.IsAdmin(User).Returns(isAdmin);
        var eventId = Guid.NewGuid();
        permissions.CanSeeAccessCodeAsync(User, eventId, Arg.Any<CancellationToken>()).Returns(hasRight);
        Assert.Equal(expected, await CryptCodeAccess.CanSeeAsync(User, permissions, eventId));
    }
}
