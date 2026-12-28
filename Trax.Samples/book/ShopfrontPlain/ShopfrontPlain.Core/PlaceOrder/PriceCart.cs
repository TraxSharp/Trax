using ShopfrontPlain.Catalogue;

namespace ShopfrontPlain.PlaceOrder;

public sealed class PriceCart(Inventory inventory, ILogger<PriceCart> logger)
{
    public async Task<PricedCart> Run(PlaceOrderInput input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
            throw new OrderRefusedException("The cart is empty.");

        var prices = await inventory
            .PricesOf([.. input.Lines.Select(l => l.Sku)], ct)
            .ConfigureAwait(false);

        var lines = input
            .Lines.Select(line =>
            {
                if (line.Quantity < 1)
                    throw new OrderRefusedException(
                        $"{line.Sku}: the quantity must be at least 1."
                    );
                if (!prices.TryGetValue(line.Sku, out var price))
                    throw new OrderRefusedException($"{line.Sku} is not in the catalogue.");
                return new PricedLine(line.Sku, line.Quantity, price);
            })
            .ToList();

        var cart = new PricedCart(lines, lines.Sum(l => l.UnitPrice * l.Quantity));
        logger.LogInformation("Priced {Count} lines at {Total}", lines.Count, cart.Total);
        return cart;
    }
}
