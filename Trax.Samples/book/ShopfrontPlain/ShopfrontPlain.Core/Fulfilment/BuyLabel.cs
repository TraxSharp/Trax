using ShopfrontPlain.Couriers;
using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Fulfilment;

public sealed class BuyLabel(ICourier courier, ILogger<BuyLabel> logger)
{
    // Priced by what the box weighs. The courier keys a label by its order, so asking twice buys one.
    public async Task<ShippingLabel> Run(
        FulfilOrderInput order,
        Box box,
        CourierRates rates,
        CancellationToken ct
    )
    {
        var price = rates.Base + rates.PerKilogram * box.Kilograms;
        var trackingNumber = await courier.BuyLabel(order.OrderId, price, ct).ConfigureAwait(false);
        logger.LogInformation("Bought label {TrackingNumber} for {Price}", trackingNumber, price);
        return new ShippingLabel(trackingNumber, price);
    }
}
