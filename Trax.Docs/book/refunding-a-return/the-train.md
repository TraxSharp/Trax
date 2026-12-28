---
title: "16.3 The train"
description: "Chapter 16 of the Trax book, section 3: The train."
type: tutorial
area: general
parent: "16. Refunding a return"
grand_parent: The Trax book
nav_order: 3
snippet_context: none
follows: book/refunding-a-return/the-questions
---

# 16.3 The train

The refund runs on the worker, where nobody is signed in, and the shop shows an order only to its
customer. So the order is not read here. The check reads it while the customer is still the
caller, and hands the refund what it needs in its input ([16.4](/docs/book/refunding-a-return/schedule-it)).

`Shopfront.Core/Trains/RefundReturn/RefundReturnInput.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/RefundReturnInput.cs
using Trax.Effect.Models.Manifest;

namespace Shopfront.Trains.RefundReturn;

// The return the check accepted, with what was paid for the order. The refund runs on the worker
// with nobody signed in, and the shop shows an order only to its customer, so the order is read
// before the refund is scheduled, while the customer is still the caller. A retry is linked to the
// run it repeats only when its input is the same, so nothing that changes between attempts goes in
// here.
public record RefundReturnInput : IManifestProperties
{
    public required string OrderId { get; init; }
    public required string CustomerId { get; init; }
    public required string Reason { get; init; }
    public required decimal Paid { get; init; }
    public required string TransactionId { get; init; }
}
```

`Shopfront.Core/Trains/RefundReturn/Models/RefundAmount.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Models/RefundAmount.cs
namespace Shopfront.Trains.RefundReturn.Models;

// How much goes back, and why that much.
public sealed record RefundAmount(decimal Amount, string Why);
```

`Shopfront.Core/Trains/RefundReturn/Models/RefundOutcome.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Models/RefundOutcome.cs
namespace Shopfront.Trains.RefundReturn.Models;

// What happened to the refund. Both tracks of the gate end in one, and the checkpoint keeps it. A
// retry that starts from the checkpoint has this and nothing else, so it carries the customer the
// email goes to.
public sealed record RefundOutcome(
    Guid OrderId,
    string CustomerId,
    decimal Amount,
    bool Refunded,
    string? RefundId
);
```

The chain:

`Shopfront.Core/Trains/RefundReturn/RefundReturnTrain.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/RefundReturnTrain.cs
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
```

Read it top to bottom:

1. **`LoadRefundCase`** turns the input into the case.
2. **`Decide`** asks both questions of the return reader and stores the answers. It routes nothing.
3. **`Switch<WhatWentWrong>`** routes on the first answer: our mistake refunds in full, a change of
   mind keeps the return postage.

`LoadRefundCaseJunction`, `RefundInFullJunction` and `RefundLessPostageJunction` are inline
steps: a name and a lambda whose parameters are the values it reads from Memory. Each is a line of
arithmetic, so a class of its own would only hold the line. The run records an inline step under
its name, as it records a junction. A lambda may read only its parameters: one that captures
anything is refused when the chain is read.
4. **`Gate<RefundWithoutACheck>`** routes on the second: at 0.8 or more the refund is paid,
   below it staff are asked to look.
5. **`Checkpoint<RefundOutcome>`** stores the outcome once either track has made one.
6. **`EmailCustomer`** tells the customer.

The junctions that do something take the case and the amount as the parameters of their `Run`:

`Shopfront.Core/Trains/RefundReturn/Junctions/IssueRefundJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Junctions/IssueRefundJunction.cs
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
```

`Shopfront.Core/Trains/RefundReturn/Junctions/AskStaffJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Junctions/AskStaffJunction.cs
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
```

`Shopfront.Core/Trains/RefundReturn/Junctions/EmailCustomerJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Junctions/EmailCustomerJunction.cs
using System.Globalization;
using Shopfront.Mail;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Tells the customer what happened to their return. It runs after the checkpoint, so it takes
// only what the checkpoint keeps: a retry that starts there has nothing else.
internal sealed class EmailCustomerJunction(ICustomerMailer mail)
    : EffectJunction<RefundOutcome, RefundOutcome>
{
    public override async Task<RefundOutcome> Run(RefundOutcome input)
    {
        var message = input.Refunded
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"We have refunded {input.Amount:0.00} for your return."
            )
            : "We have your return. A member of staff will look at it shortly.";
        await mail.Send(input.CustomerId, message, CancellationToken).ConfigureAwait(false);
        return input;
    }
}
```

- **A step after a checkpoint takes only what the checkpoint keeps.** A retry that starts at the
  checkpoint restores the `RefundOutcome` and nothing else: the case, the amount and the answers
  are not in Memory. Had `EmailCustomer` taken the case as well, Trax would refuse to resume there,
  and the retry would run from the top and refund again. That is why the outcome carries the
  customer.
- **Nothing calls it but the scheduler.** It has no `[TraxAuthorize]` and is not exposed over
  GraphQL. Staff see its runs, its steps and its answers in the console, as they see every run.

## SDK Reference

> [Decide](/docs/sdk-reference/train-methods/decide) | [Switch](/docs/sdk-reference/train-methods/switch) | [Gate](/docs/sdk-reference/train-methods/gate) | [Checkpoint](/docs/sdk-reference/train-methods/checkpoint) | [Checkpoints and branches](/docs/core/checkpoints-and-branches) | [Chain](/docs/sdk-reference/train-methods/chain)

---

Next: [16.4 Schedule it](/docs/book/refunding-a-return/schedule-it)
