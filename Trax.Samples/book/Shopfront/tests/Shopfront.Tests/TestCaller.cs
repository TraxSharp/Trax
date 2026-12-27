using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Shopfront.Auth;
using Trax.Api.Auth;
using Trax.Api.Auth.Jwt;
using Trax.Mediator.Services.TrustedExecution;

namespace Shopfront.Tests;

// The caller a context is built for, signed in as a bearer token's caller is: TraxJwt:<user>.
internal static class TestCaller
{
    public static TraxCaller Staff { get; } = As("lin", Roles.Staff);

    public static TraxCaller Customer(string user) => As(user, Roles.Customer);

    private static TraxCaller As(string user, string role) =>
        new(
            new SignedIn(
                new TraxPrincipal(user, user, [role]).ToClaimsPrincipal(JwtDefaults.SchemeName)
            ),
            new TrustedExecutionScope()
        );

    // A request that is always there, unlike HttpContextAccessor's, which follows the async flow.
    private sealed class SignedIn(ClaimsPrincipal user) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext { User = user };
    }
}
