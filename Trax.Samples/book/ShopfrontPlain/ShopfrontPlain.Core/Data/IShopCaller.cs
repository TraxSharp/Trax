namespace ShopfrontPlain.Data;

// Who is reading, as the shop's query filters see it.
public interface IShopCaller
{
    string? CustomerId { get; }
    bool IsStaff { get; }
}
