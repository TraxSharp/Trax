using ShopfrontPlain.PlaceOrder;

namespace ShopfrontPlain.Orders;

// The run that placed the order, to follow its steps, and what it returned.
public sealed record PlacedOrder(Guid RunId, PlaceOrderOutput Output);
