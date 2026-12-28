using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Trax.Api.GraphQL.Testing;

/// <summary>
/// The request a train test runs in: one context, whose user is the test's caller, on every thread. A train run
/// through the bus has no request of its own, so this is the one <see cref="Trax.Api.Auth.TraxCaller"/> reads.
/// </summary>
internal sealed class CallerContextAccessor(ClaimsPrincipal user) : IHttpContextAccessor
{
    public HttpContext? HttpContext { get; set; } = new DefaultHttpContext { User = user };
}
