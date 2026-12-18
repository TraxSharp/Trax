using Shopfront.Trains.ReturnOrder;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.ApproveReturn.Junctions;

// Staff accepted the return: it is refunded with no check of its own.
internal sealed class StaffAcceptedJunction : EffectJunction<ReturnOrderInput, ReturnOrderOutput>
{
    public override Task<ReturnOrderOutput> Run(ReturnOrderInput input) =>
        Task.FromResult(new ReturnOrderOutput(Accepted: true));
}
