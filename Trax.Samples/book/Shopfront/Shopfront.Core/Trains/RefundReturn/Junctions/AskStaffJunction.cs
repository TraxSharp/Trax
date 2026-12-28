using System.Globalization;
using Shopfront.Staff;
using Shopfront.Trains.RefundReturn.Models;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Not paid yet: staff are told, and a person decides.
internal sealed class AskStaffJunction(IStaffNotifier staff)
{
    public async Task<RefundOutcome> Run(
        RefundCase refund,
        RefundAmount amount,
        CancellationToken ct
    )
    {
        await staff
            .Notify(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A refund of {amount.Amount:0.00} for order {refund.OrderId} waits for a person: \"{refund.Reason}\""
                ),
                ct
            )
            .ConfigureAwait(false);
        return new RefundOutcome(
            refund.OrderId,
            refund.CustomerId,
            amount.Amount,
            Refunded: false,
            RefundId: null
        );
    }
}
