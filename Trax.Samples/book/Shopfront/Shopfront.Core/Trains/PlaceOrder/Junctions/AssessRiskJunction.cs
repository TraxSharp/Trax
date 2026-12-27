using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Shopfront.Fraud;
using Shopfront.Trains.PlaceOrder.Models;

namespace Shopfront.Trains.PlaceOrder.Junctions;

internal sealed class AssessRiskJunction(IShopfrontDbContext db)
{
    public async Task<OrderRisk> Run(Customer customer, PricedCart cart, CancellationToken ct)
    {
        var ordered = await db
            .Orders.AnyAsync(o => o.CustomerId == customer.Id, ct)
            .ConfigureAwait(false);
        return new OrderRisk(customer.Id, cart.Total, FirstOrder: !ordered);
    }
}
