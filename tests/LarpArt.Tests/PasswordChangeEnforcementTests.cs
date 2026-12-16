using System.Security.Claims;
using LarpArt.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LarpArt.Tests;

public class PasswordChangeEnforcementTests
{
    private static async Task<(HttpContext Context, bool NextCalled, ClaimsPrincipal? UserSeenByNext)> RunAsync(
        string method, string path, bool mustChange, params object[] endpointMetadata)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()) };
        if (mustChange) claims.Add(new Claim(PasswordChangeEnforcementMiddleware.ClaimType, "1"));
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
        var middleware = new PasswordChangeEnforcementMiddleware(ctx => { nextCalled = true; seen = ctx.User; return Task.CompletedTask; });
        await middleware.InvokeAsync(context);
        return (context, nextCalled, seen);
    }

    [Fact]
    public async Task AuthorizedEndpoint_IsBlockedWhilePasswordMustChange()
    {
        var (context, nextCalled, _) = await RunAsync("GET", "/api/admin/users", true, new AuthorizeAttribute());

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task AuthorizedEndpoint_WorksAfterPasswordChange()
    {
        var (_, nextCalled, seen) = await RunAsync("GET", "/api/admin/users", false, new AuthorizeAttribute());

        Assert.True(nextCalled);
        Assert.True(seen!.Identity!.IsAuthenticated);
    }

    [Theory]
    [InlineData("POST", "/api/auth/change-password")]
    [InlineData("GET", "/api/auth/me")]
    public async Task ChangePasswordAndOwnProfile_StayAllowed(string method, string path)
    {
        var (_, nextCalled, seen) = await RunAsync(method, path, true, new AuthorizeAttribute());

        Assert.True(nextCalled);
        Assert.True(seen!.Identity!.IsAuthenticated);
    }

    [Fact]
    public async Task ChangingProfile_IsBlocked()
    {
        var (_, nextCalled, _) = await RunAsync("PUT", "/api/auth/me", true, new AuthorizeAttribute());

        Assert.False(nextCalled);
    }

    [Fact]
    public async Task PublicEndpoint_RunsAsAnonymous()
    {
        var (_, nextCalled, seen) = await RunAsync("GET", "/api/pages/start", true);

        Assert.True(nextCalled);
        Assert.False(seen!.Identity?.IsAuthenticated ?? false);
    }

    [Fact]
    public async Task AllowAnonymousEndpoint_RunsAsAnonymous()
    {
        var (_, nextCalled, seen) = await RunAsync("GET", "/api/x", true, new AuthorizeAttribute(), new AllowAnonymousAttribute());

        Assert.True(nextCalled);
        Assert.False(seen!.Identity?.IsAuthenticated ?? false);
    }
}
