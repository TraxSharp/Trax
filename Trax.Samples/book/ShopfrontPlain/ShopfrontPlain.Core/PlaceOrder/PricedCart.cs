namespace ShopfrontPlain.PlaceOrder;

public sealed record PricedCart(IReadOnlyList<PricedLine> Lines, decimal Total)
{
    public IReadOnlyList<(string Sku, int Quantity)> Quantities() =>
        [.. Lines.Select(l => (l.Sku, l.Quantity))];
}
