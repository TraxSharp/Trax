namespace ShopfrontPlain.Restock;

public sealed record RestockOutput(IReadOnlyList<Delivery> Delivered);
