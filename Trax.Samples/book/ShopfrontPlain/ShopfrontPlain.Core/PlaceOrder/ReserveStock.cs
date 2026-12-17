using ShopfrontPlain.Catalogue;

namespace ShopfrontPlain.PlaceOrder;

public sealed class ReserveStock(Inventory inventory, ILogger<ReserveStock> logger)
{
    public async Task Run(PricedCart cart, CancellationToken ct)
    {
        var shortSku = await inventory.TryReserve(cart.Quantities(), ct).ConfigureAwait(false);
        if (shortSku is not null)
            throw new OrderRefusedException($"{shortSku} is out of stock.");
        logger.LogInformation("Reserved stock for {Count} lines", cart.Lines.Count);
    }
}
