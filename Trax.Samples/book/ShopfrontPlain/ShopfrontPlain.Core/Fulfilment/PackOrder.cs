using ShopfrontPlain.Warehouse;

namespace ShopfrontPlain.Fulfilment;

public sealed class PackOrder(IWarehouse warehouse, ILogger<PackOrder> logger)
{
    public async Task<FulfilOrderOutput> Run(
        FulfilOrderInput order,
        ShippingLabel label,
        CancellationToken ct
    )
    {
        logger.LogInformation("Packing order {OrderId}", order.OrderId);
        await warehouse
            .Pack(order.OrderId, order.Items, label.TrackingNumber, ct)
            .ConfigureAwait(false);
        logger.LogInformation(
            "Packed order {OrderId} as {TrackingNumber}",
            order.OrderId,
            label.TrackingNumber
        );
        return new FulfilOrderOutput(order.OrderId, label.TrackingNumber);
    }
}
