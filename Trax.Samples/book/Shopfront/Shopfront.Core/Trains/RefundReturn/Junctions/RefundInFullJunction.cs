using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Our mistake: everything the customer paid comes back, and the shop pays for the return.
internal sealed class RefundInFullJunction : EffectJunction<RefundCase, RefundAmount>
{
    public override Task<RefundAmount> Run(RefundCase refund) =>
        Task.FromResult(new RefundAmount(refund.Paid, "in full"));
}
