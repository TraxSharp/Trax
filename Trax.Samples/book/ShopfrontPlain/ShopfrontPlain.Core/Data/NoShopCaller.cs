namespace ShopfrontPlain.Data;

// Nobody: a context built with no caller, by a tool or at startup, sees no orders.
public sealed class NoShopCaller : IShopCaller
{
    public static readonly NoShopCaller Instance = new();

    public string? CustomerId => null;
    public bool IsStaff => false;
}
