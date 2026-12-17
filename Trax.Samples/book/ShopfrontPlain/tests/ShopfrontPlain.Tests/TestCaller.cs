using ShopfrontPlain.Data;

namespace ShopfrontPlain.Tests;

internal sealed record TestCaller(string? CustomerId, bool IsStaff) : IShopCaller
{
    public static readonly TestCaller Staff = new(CustomerId: null, IsStaff: true);

    public static TestCaller Customer(string id) => new(id, IsStaff: false);
}
