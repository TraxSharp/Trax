using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Shopfront.Trains.RefundReturn;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Scheduler.Services.TraxScheduler;

namespace Shopfront.Trains.ReturnOrder.Junctions;

// An accepted return is refunded by a run of its own, scheduled once with retries: a refund that
// fails part way is tried again, without the customer waiting on it. A refused return refunds
// nothing. The order is read here, where the customer is the caller, because the refund runs on
// the worker, where nobody is.
internal sealed class ScheduleRefundJunction(IShopfrontDbContext db, ITraxScheduler scheduler)
{
    public const int MaxRetries = 2;

    public async Task<ReturnOrderOutput> Run(
        ReturnOrderInput input,
        ReturnOrderOutput check,
        CancellationToken ct
    )
    {
        if (!check.Accepted)
            return check;

        var orderId = Guid.Parse(input.OrderId, CultureInfo.InvariantCulture);
        var order = await db
            .Orders.AsNoTracking()
            .SingleAsync(o => o.Id == orderId, ct)
            .ConfigureAwait(false);

        await scheduler
            .ScheduleOnceAsync<IRefundReturnTrain, RefundReturnInput, RefundOutcome>(
                $"refund-{input.OrderId}",
                new RefundReturnInput
                {
                    OrderId = input.OrderId,
                    CustomerId = order.CustomerId,
                    Reason = input.Reason,
                    Paid = order.Total,
                    TransactionId = order.TransactionId,
                },
                TimeSpan.Zero,
                options => options.MaxRetries(MaxRetries),
                ct
            )
            .ConfigureAwait(false);
        return check;
    }
}
