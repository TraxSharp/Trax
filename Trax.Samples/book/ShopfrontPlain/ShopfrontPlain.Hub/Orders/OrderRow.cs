namespace ShopfrontPlain.Orders;

public sealed record OrderRow(Guid Id, string CustomerId, decimal Total, DateTime PlacedAt);
