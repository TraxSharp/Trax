using Shopfront.Data;

namespace ShopfrontRecordings;

// Staff, who read every order and product: the recorder's own reads of the shop's database.
internal sealed class StaffCaller : IShopfrontCaller
{
    public static readonly StaffCaller Instance = new();

    public string? CustomerId => null;

    public bool IsStaff => true;
}
