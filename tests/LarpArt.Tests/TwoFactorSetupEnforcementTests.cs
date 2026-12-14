using System.Security.Claims;
using LarpArt.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LarpArt.Tests;

// Zwei-Faktor-Anmeldung ist Pflicht, aber noch nicht eingerichtet: nur Konto lesen, Passwort ändern und 2FA einrichten.
public class TwoFactorSetupEnforcementTests
{
    private static async Task<(HttpContext Context, bool NextCalled, ClaimsPrincipal? UserSeenByNext)> RunAsync(
        string method, string path, bool mustSetUp, params object[] endpointMetadata)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()) };
        if (mustSetUp) claims.Add(new Claim(TwoFactorSetupEnforcementMiddleware.ClaimType, "1"));
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
            Response = { Body = new MemoryStream() },
        };
        context.Request.Method = method;
        context.Request.Path = path;
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(endpointMetadata), "test"));

        var nextCalled = false;
        ClaimsPrincipal? seen = null;
        var middleware = new TwoFactorSetupEnforcementMiddleware(ctx => { nextCalled = true; seen = ctx.User; return Task.CompletedTask; });
        await middleware.InvokeAsync(context);
        return (context, nextCalled, seen);
    }

    [Fact]
    public async Task AuthorizedEndpoint_IsBlockedUntilSetUp()
    {
        var (context, nextCalled, _) = await RunAsync("GET", "/api/admin/users", true, new AuthorizeAttribute());

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        Assert.Contains("requiresTwoFactorSetup", new StreamReader(context.Response.Body).ReadToEnd());
    }

    [Theory]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("POST", "/api/auth/change-password")]
    [InlineData("GET", "/api/auth/two-factor")]
    [InlineData("POST", "/api/auth/two-factor/app/start")]
    [InlineData("POST", "/api/auth/two-factor/email/confirm")]
    public async Task OwnAccountAndSetup_StayAllowed(string method, string path)
    {
        var (_, nextCalled, seen) = await RunAsync(method, path, true, new AuthorizeAttribute());

        Assert.True(nextCalled);
        Assert.True(seen!.Identity!.IsAuthenticated);
    }

    [Theory]
    [InlineData("PUT", "/api/auth/me")]
    [InlineData("POST", "/api/auth/two-factorx")]
    [InlineData("POST", "/api/checkin/v2/sessions")]
    public async Task OtherEndpoints_AreBlocked(string method, string path)
    {
        var (_, nextCalled, _) = await RunAsync(method, path, true, new AuthorizeAttribute());

        Assert.False(nextCalled);
    }

    [Fact]
    public async Task WithoutClaim_NothingChanges()
    {
        var (_, nextCalled, seen) = await RunAsync("GET", "/api/admin/users", false, new AuthorizeAttribute());

        Assert.True(nextCalled);
        Assert.True(seen!.Identity!.IsAuthenticated);
    }

    [Fact]
    public async Task PublicEndpoint_RunsAsAnonymous()
    {
        var (_, nextCalled, seen) = await RunAsync("GET", "/api/pages/start", true);

        Assert.True(nextCalled);
        Assert.False(seen!.Identity?.IsAuthenticated ?? false);
    }
}
