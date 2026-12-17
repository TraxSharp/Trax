namespace ShopfrontPlain.PlaceOrder;

public sealed record PlaceOrderOutput(Guid OrderId, decimal Total, string TransactionId);
