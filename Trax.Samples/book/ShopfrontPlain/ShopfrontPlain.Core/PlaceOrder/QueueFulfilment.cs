using ShopfrontPlain.Data;
using ShopfrontPlain.Fulfilment;
using ShopfrontPlain.Orders;
using ShopfrontPlain.Runs;

namespace ShopfrontPlain.PlaceOrder;

public static class QueueFulfilment
{
    // Queues the order's fulfilment as a run for the worker, saved with the order itself: no order
    // without its fulfilment, and no fulfilment without its order.
    // One order is fulfilled by one run at a time, however often it is queued.
    public static void Add(ShopDbContext db, Order order, DateTime now)
    {
        var run = Run.Queued(
            FulfilOrderInput.RunName,
            order.CustomerId,
            new FulfilOrderInput(order.Id, order.Items.Sum(i => i.Quantity)),
            now
        );
        run.SubjectKey = $"order:{order.Id}";
        db.Runs.Add(run);
    }
}
