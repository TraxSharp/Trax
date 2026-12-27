using Shopfront.Data;
using Shopfront.Data.Models;
using Shopfront.Trains.PlaceOrder.Models;

namespace Shopfront.Trains.PlaceOrder.Junctions;

internal sealed class ConfirmOrderJunction(
    IShopfrontDbContext db,
    ILogger<ConfirmOrderJunction> logger,
    TimeProvider clock
)
{
    public async Task<PlaceOrderOutput> Run(
        Customer customer,
        PricedCart cart,
        Payment payment,
        CancellationToken ct
    )
    {
        var order = new Order
        {
            Id = Guid.NewGuid(),
            CustomerId = customer.Id,
            Total = cart.Total,
            TransactionId = payment.TransactionId,
            PlacedAt = clock.GetUtcNow().UtcDateTime,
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
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        logger.LogInformation("Confirmed order {OrderId}", order.Id);
        return new PlaceOrderOutput(order.Id, order.Total, order.TransactionId);
    }
}
