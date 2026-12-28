using ShopfrontPlain.Data;
using ShopfrontPlain.Orders;
using ShopfrontPlain.Refunds;

namespace ShopfrontPlain.Returns;

public static class QueueRefund
{
    // Queues an accepted return's refund, saved with the move to Accepted. The order is read now,
    // under the return's owner, and what the refund needs from it is copied: the worker reads no
    // orders while it refunds.
    public static void Add(ShopDbContext db, OrderReturn ret, Order order, DateTime now) =>
        db.Refunds.Add(
            new Refund
            {
                ReturnId = ret.Id,
                OrderId = order.Id,
                CustomerId = order.CustomerId,
                Reason = ret.Reason ?? "",
                Paid = order.Total,
                TransactionId = order.TransactionId,
                State = RefundState.Waiting,
                NextTryAt = now,
                CreatedAt = now,
            }
        );
}
