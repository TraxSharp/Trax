using Shopfront.Auth;
using Shopfront.Trains.ReturnOrder;
using Shopfront.Trains.ReturnOrder.Junctions;
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.ApproveReturn;

// Run by a return's Refunding state, which staff put it in when they accept a return the check
// could not decide. It refunds as the check's acceptance does; the run acts for the return's owner.
[TraxAuthorize(Roles = Roles.Staff)]
public partial class ApproveReturnTrain : ServiceTrain<ReturnOrderInput, ReturnOrderOutput>
{
    protected override Task<Either<Exception, ReturnOrderOutput>> Junctions() =>
        // Staff accepted the return: it is refunded with no check of its own.
        Chain(
                "StaffAcceptedJunction",
                (ReturnOrderInput _) => new ReturnOrderOutput(Accepted: true)
            )
            .Chain<ScheduleRefundJunction>()
            .Resolve();
}
