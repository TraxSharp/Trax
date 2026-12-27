using System.Text.Json;
using Shopfront.Trains.FulfilOrder;
using Shopfront.Trains.PlaceOrder.Models;
using Trax.Core.Extensions;
using Trax.Mediator.Services.TrainExecution;

namespace Shopfront.Trains.PlaceOrder.Junctions;

internal sealed class QueueFulfilmentJunction(
    ITrainExecutionService trains,
    ILogger<QueueFulfilmentJunction> logger
)
{
    public async Task Run(PlaceOrderOutput order, PricedCart cart, CancellationToken ct)
    {
        var queued = await trains
            .QueueAsync(
                typeof(IFulfilOrderTrain).FullName.NotNull(),
                JsonSerializer.Serialize(
                    new FulfilOrderInput
                    {
                        OrderId = order.OrderId,
                        Items = cart.Lines.Sum(l => l.Quantity),
                    }
                ),
                ct: ct
            )
            .ConfigureAwait(false);
        logger.LogInformation(
            "Queued fulfilment of {OrderId} as work queue entry {Entry}",
            order.OrderId,
            queued.WorkQueueId
        );
    }
}
