using ShopfrontPlain.Data;
using ShopfrontPlain.Orders;

namespace ShopfrontPlain.PlaceOrder;

public sealed class ConfirmOrder(ShopDbContext db, TimeProvider clock, ILogger<ConfirmOrder> logger)
{
    public async Task<PlaceOrderOutput> Run(
        string customerId,
        PricedCart cart,
        Payment payment,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var order = new Order
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            Total = cart.Total,
            TransactionId = payment.TransactionId,
            PlacedAt = now,
            Items =
            [
                .. cart.Lines.Select(l => new OrderItem
                {
                    Sku = l.Sku,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                }),
            ],
        };
        db.Orders.Add(order);
        QueueFulfilment.Add(db, order, now);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        logger.LogInformation("Confirmed order {OrderId}", order.Id);
        return new PlaceOrderOutput(order.Id, order.Total, order.TransactionId);
    }
}
