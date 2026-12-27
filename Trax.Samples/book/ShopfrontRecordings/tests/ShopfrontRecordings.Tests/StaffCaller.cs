using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Shopfront.Auth;
using Trax.Api.Auth;
using Trax.Mediator.Services.TrustedExecution;

namespace ShopfrontRecordings;

// Staff, who read every order and product: the recorder's own reads of the shop's database, signed
// in as a bearer token's staff member is.
internal static class StaffCaller
{
    public static TraxCaller Instance { get; } =
        new(
            new SignedIn(
                new TraxPrincipal("lin", "lin", [Roles.Staff]).ToClaimsPrincipal("TraxJwt")
            ),
            new TrustedExecutionScope()
        );

    // A request that is always there, unlike HttpContextAccessor's, which follows the async flow.
    private sealed class SignedIn(ClaimsPrincipal user) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext { User = user };
    }
}
