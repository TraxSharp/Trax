using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// The customer changed their mind: the return postage comes off the refund.
internal sealed class RefundLessPostageJunction : EffectJunction<RefundCase, RefundAmount>
{
    public const decimal ReturnPostage = 4.95m;

    public override Task<RefundAmount> Run(RefundCase refund) =>
        Task.FromResult(
            new RefundAmount(
                Math.Max(refund.Paid - ReturnPostage, 0m),
                "less the return postage"
            )
        );
}
