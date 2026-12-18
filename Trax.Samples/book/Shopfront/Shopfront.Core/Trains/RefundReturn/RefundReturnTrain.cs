using Shopfront.Returns;
using Shopfront.Trains.RefundReturn.Junctions;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.RefundReturn;

// Scheduled by the return check once it accepts a return, with retries. A retry runs from the
// top with both answers replayed, or, once the refund is made, from the checkpoint.
public class RefundReturnTrain : ServiceTrain<RefundReturnInput, RefundOutcome>, IRefundReturnTrain
{
    protected override Task<Either<Exception, RefundOutcome>> Junctions() =>
        Chain<LoadRefundCaseJunction>()
            // One call asks both questions about the customer's reason.
            .Decide<RefundCase>(q =>
                q.Choice<WhatWentWrong>().YesNo<RefundWithoutACheck>().DecidedBy<ReturnReader>()
            )
            .Switch<WhatWentWrong>(fault =>
                fault
                    .When(WhatWentWrong.OurMistake, t => t.Chain<RefundInFullJunction>())
                    .When(WhatWentWrong.ChangedMind, t => t.Chain<RefundLessPostageJunction>())
            )
            .Gate<RefundWithoutACheck>(check =>
                check
                    .Yes(t => t.Chain<IssueRefundJunction>(), atLeast: 0.8)
                    .No(t => t.Chain<AskStaffJunction>(), below: 0.8)
            )
            // The refund is made: a retry after this starts here, so it is not made twice.
            .Checkpoint<RefundOutcome>()
            .Chain<EmailCustomerJunction>()
            .Resolve();
}
