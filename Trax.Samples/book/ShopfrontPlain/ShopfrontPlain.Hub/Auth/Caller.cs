using System.Security.Claims;

namespace ShopfrontPlain.Auth;

public static class Caller
{
    // The signed-in caller's id, the token's sub.
    public static string Id(ClaimsPrincipal user) =>
        user.Identity?.Name ?? throw new InvalidOperationException("A signed-in caller has no id.");
}
