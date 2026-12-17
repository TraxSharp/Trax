using ShopfrontPlain.Data;

namespace ShopfrontPlain.Auth;

// The caller on the worker, where nobody is signed in: the customer whose work it runs, set by the
// runner when it claims the work. Nobody until then.
public sealed class RunCaller : IShopCaller
{
    public string? CustomerId { get; set; }
    public bool IsStaff => false;
}
