using Shopfront.Payments;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Gives the money back through the payment provider, against the order's charge.
internal sealed class IssueRefundJunction(IRefundProvider payments)
    : EffectJunction<(RefundCase Refund, RefundAmount Amount), RefundOutcome>
{
    public override async Task<RefundOutcome> Run((RefundCase Refund, RefundAmount Amount) input)
    {
        var refundId = await payments
            .Refund(input.Refund.TransactionId, input.Amount.Amount, CancellationToken)
            .ConfigureAwait(false);
        return new RefundOutcome(
            input.Refund.OrderId,
            input.Refund.CustomerId,
            input.Amount.Amount,
            Refunded: true,
            RefundId: refundId
        );
    }
}
