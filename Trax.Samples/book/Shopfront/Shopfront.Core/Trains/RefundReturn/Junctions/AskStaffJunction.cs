using System.Globalization;
using Shopfront.Staff;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Not paid yet: staff are told, and a person decides.
internal sealed class AskStaffJunction(IStaffNotifier staff)
    : EffectJunction<(RefundCase Refund, RefundAmount Amount), RefundOutcome>
{
    public override async Task<RefundOutcome> Run((RefundCase Refund, RefundAmount Amount) input)
    {
        await staff
            .Notify(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A refund of {input.Amount.Amount:0.00} for order {input.Refund.OrderId} waits for a person: \"{input.Refund.Reason}\""
                ),
                CancellationToken
            )
            .ConfigureAwait(false);
        return new RefundOutcome(
            input.Refund.OrderId,
            input.Refund.CustomerId,
            input.Amount.Amount,
            Refunded: false,
            RefundId: null
        );
    }
}
