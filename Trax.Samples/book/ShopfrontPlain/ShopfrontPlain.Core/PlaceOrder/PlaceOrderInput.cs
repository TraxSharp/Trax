namespace ShopfrontPlain.PlaceOrder;

// What the caller chooses: the lines and the payment token. The customer is the caller.
public sealed record PlaceOrderInput(IReadOnlyList<OrderLine> Lines, string PaymentToken);
