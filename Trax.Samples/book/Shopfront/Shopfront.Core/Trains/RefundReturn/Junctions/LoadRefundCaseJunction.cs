using System.Globalization;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// The case the questions are asked about: the order, why it came back and what was paid for it.
internal sealed class LoadRefundCaseJunction : EffectJunction<RefundReturnInput, RefundCase>
{
    public override Task<RefundCase> Run(RefundReturnInput input) =>
        Task.FromResult(
            new RefundCase(
                Guid.Parse(input.OrderId, CultureInfo.InvariantCulture),
                input.CustomerId,
                input.Reason,
                input.Paid,
                input.TransactionId
            )
        );
}
