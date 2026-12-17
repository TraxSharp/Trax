namespace ShopfrontPlain.PlaceOrder;

public sealed record PricedLine(string Sku, int Quantity, decimal UnitPrice);
