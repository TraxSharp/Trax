using Shopfront.Payments;
using Shopfront.Trains.RefundReturn.Models;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Gives the money back through the payment provider, against the order's charge.
internal sealed class IssueRefundJunction(IRefundProvider payments)
{
    public async Task<RefundOutcome> Run(
        RefundCase refund,
        RefundAmount amount,
        CancellationToken ct
    )
    {
        var refundId = await payments
            .Refund(refund.TransactionId, amount.Amount, ct)
            .ConfigureAwait(false);
        return new RefundOutcome(
            refund.OrderId,
            refund.CustomerId,
            amount.Amount,
            Refunded: true,
            RefundId: refundId
        );
    }
}
