using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;
using ShopfrontPlain.Fraud;

namespace ShopfrontPlain.PlaceOrder;

// What the fraud question is asked about: the total, and whether the customer has ordered before.
public sealed class AssessRisk(ShopDbContext db)
{
    public async Task<OrderRisk> Run(string customerId, PricedCart cart, CancellationToken ct)
    {
        var ordered = await db
            .Orders.AnyAsync(o => o.CustomerId == customerId, ct)
            .ConfigureAwait(false);
        return new OrderRisk(customerId, cart.Total, FirstOrder: !ordered);
    }
}
