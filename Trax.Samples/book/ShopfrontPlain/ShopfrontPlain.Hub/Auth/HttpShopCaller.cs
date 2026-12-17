using ShopfrontPlain.Data;

namespace ShopfrontPlain.Auth;

// The signed-in caller of the request, as the shop's query filters see it.
public sealed class HttpShopCaller(IHttpContextAccessor http) : IShopCaller
{
    public string? CustomerId =>
        http.HttpContext?.User.Identity is { IsAuthenticated: true, Name: { } name } ? name : null;

    public bool IsStaff => http.HttpContext?.User.IsInRole(Roles.Staff) == true;
}
