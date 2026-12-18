using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Shopfront.Trains.RefundReturn;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;
using Trax.Scheduler.Services.TraxScheduler;

namespace Shopfront.Trains.ReturnOrder.Junctions;

// An accepted return is refunded by a run of its own, scheduled once with retries: a refund that
// fails part way is tried again, without the customer waiting on it. A refused return refunds
// nothing. The order is read here, where the customer is the caller, because the refund runs on
// the worker, where nobody is.
internal sealed class ScheduleRefundJunction(IShopfrontDbContext db, ITraxScheduler scheduler)
    : EffectJunction<(ReturnOrderInput Return, ReturnOrderOutput Check), ReturnOrderOutput>
{
    public const int MaxRetries = 2;

    public override async Task<ReturnOrderOutput> Run(
        (ReturnOrderInput Return, ReturnOrderOutput Check) input
    )
    {
        if (!input.Check.Accepted)
            return input.Check;

        var orderId = Guid.Parse(input.Return.OrderId, CultureInfo.InvariantCulture);
        var order = await db
            .Orders.AsNoTracking()
            .SingleAsync(o => o.Id == orderId, CancellationToken)
            .ConfigureAwait(false);

        await scheduler
            .ScheduleOnceAsync<IRefundReturnTrain, RefundReturnInput, RefundOutcome>(
                $"refund-{input.Return.OrderId}",
                new RefundReturnInput
                {
                    OrderId = input.Return.OrderId,
                    CustomerId = order.CustomerId,
                    Reason = input.Return.Reason,
                    Paid = order.Total,
                    TransactionId = order.TransactionId,
                },
                TimeSpan.Zero,
                options => options.MaxRetries(MaxRetries),
                CancellationToken
            )
            .ConfigureAwait(false);
        return input.Check;
    }
}
