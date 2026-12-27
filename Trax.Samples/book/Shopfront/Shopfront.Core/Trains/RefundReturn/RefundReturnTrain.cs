using System.Globalization;
using Shopfront.Returns;
using Shopfront.Trains.RefundReturn.Junctions;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.RefundReturn;

// Scheduled by the return check once it accepts a return, with retries. A retry runs from the
// top with both answers replayed, or, once the refund is made, from the checkpoint.
public partial class RefundReturnTrain : ServiceTrain<RefundReturnInput, RefundOutcome>
{
    public const decimal ReturnPostage = 4.95m;

    protected override Task<Either<Exception, RefundOutcome>> Junctions() =>
        // The case the questions are asked about: the order, why it came back and what was paid.
        Chain(
                "LoadRefundCaseJunction",
                (RefundReturnInput r) =>
                    new RefundCase(
                        Guid.Parse(r.OrderId, CultureInfo.InvariantCulture),
                        r.CustomerId,
                        r.Reason,
                        r.Paid,
                        r.TransactionId
                    )
            )
            // One call asks both questions about the customer's reason.
            .Decide<RefundCase>(q =>
                q.Choice<WhatWentWrong>().YesNo<RefundWithoutACheck>().DecidedBy<ReturnReader>()
            )
            .Switch<WhatWentWrong>(fault =>
                fault
                    // Our mistake: everything paid comes back, and the shop pays for the return.
                    .When(
                        WhatWentWrong.OurMistake,
                        t =>
                            t.Chain(
                                "RefundInFullJunction",
                                (RefundCase r) => new RefundAmount(r.Paid, "in full")
                            )
                    )
                    // The customer changed their mind: the return postage comes off.
                    .When(
                        WhatWentWrong.ChangedMind,
                        t =>
                            t.Chain(
                                "RefundLessPostageJunction",
                                (RefundCase r) =>
                                    new RefundAmount(
                                        Math.Max(r.Paid - ReturnPostage, 0m),
                                        "less the return postage"
                                    )
                            )
                    )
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
