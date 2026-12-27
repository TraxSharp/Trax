using Shopfront.Couriers;
using Shopfront.Trains.FulfilOrder.Models;
using Shopfront.Warehouse;

namespace Shopfront.Trains.FulfilOrder.Junctions;

internal sealed class BuyLabelJunction(ICourier courier, ILogger<BuyLabelJunction> logger)
{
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
