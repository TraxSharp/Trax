namespace ShopfrontPlain.Orders;

// A placed order. Fulfilment's columns come with the migration that adds fulfilment.
public sealed class Order
{
    public Guid Id { get; set; }
    public required string CustomerId { get; set; }
    public decimal Total { get; set; }
    public required string TransactionId { get; set; }
    public DateTime PlacedAt { get; set; }
    public ICollection<OrderItem> Items { get; set; } = [];
}
