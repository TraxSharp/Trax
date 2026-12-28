using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;
using ShopfrontPlain.Suppliers;

namespace ShopfrontPlain.Restock;

// Orders the short products from the supplier and adds what it sends to the stock. A supplier that
// does not answer changes nothing.
public sealed class ReceiveDelivery(
    ISupplier supplier,
    ShopDbContext db,
    ILogger<ReceiveDelivery> logger
)
{
    public async Task<RestockOutput> Run(IReadOnlyList<string> skus, CancellationToken ct)
    {
        var delivered = await supplier.Deliver(skus, ct).ConfigureAwait(false);

        foreach (var (sku, units) in delivered)
            await db
                .Products.Where(p => p.Sku == sku)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Stock, p => p.Stock + units), ct)
                .ConfigureAwait(false);

        logger.LogInformation("Received {Count} deliveries", delivered.Count);
        return new RestockOutput([.. delivered.Select(d => new Delivery(d.Sku, d.Units))]);
    }
}
