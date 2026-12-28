using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Data;

namespace ShopfrontPlain.Returns;

// Queues the refund as an accepted check does, against the return's order. The worker reads the
// order as the return's owner, so an order that is not theirs, or none, is a failure.
public sealed class RefundScheduler(ShopDbContext db) : IRefundScheduler
{
    public async Task ScheduleAsync(
        OrderReturn ret,
        string? orderId,
        DateTime now,
        CancellationToken ct
    )
    {
        var id = Guid.Parse(orderId ?? "", CultureInfo.InvariantCulture);
        var order = await db.Orders.SingleAsync(o => o.Id == id, ct).ConfigureAwait(false);
        QueueRefund.Add(db, ret, order, now);
    }
}
