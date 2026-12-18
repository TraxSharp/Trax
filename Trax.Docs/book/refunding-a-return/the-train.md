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

`Shopfront.Core/Trains/RefundReturn/IRefundReturnTrain.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/IRefundReturnTrain.cs
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.RefundReturn;

public interface IRefundReturnTrain : IServiceTrain<RefundReturnInput, RefundOutcome>;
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
```

Read it top to bottom:

1. **`LoadRefundCase`** turns the input into the case.
2. **`Decide`** asks both questions of the return reader and stores the answers. It routes nothing.
3. **`Switch<WhatWentWrong>`** routes on the first answer: our mistake refunds in full, a change of
   mind keeps the return postage.
4. **`Gate<RefundWithoutACheck>`** routes on the second: at 0.8 or more the refund is paid,
   below it staff are asked to look.
5. **`Checkpoint<RefundOutcome>`** stores the outcome once either track has made one.
6. **`EmailCustomer`** tells the customer.

The junctions:

`Shopfront.Core/Trains/RefundReturn/Junctions/LoadRefundCaseJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Junctions/LoadRefundCaseJunction.cs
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
```

`Shopfront.Core/Trains/RefundReturn/Junctions/RefundInFullJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Junctions/RefundInFullJunction.cs
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Our mistake: everything the customer paid comes back, and the shop pays for the return.
internal sealed class RefundInFullJunction : EffectJunction<RefundCase, RefundAmount>
{
    public override Task<RefundAmount> Run(RefundCase refund) =>
        Task.FromResult(new RefundAmount(refund.Paid, "in full"));
}
```

`Shopfront.Core/Trains/RefundReturn/Junctions/RefundLessPostageJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Junctions/RefundLessPostageJunction.cs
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
```

`Shopfront.Core/Trains/RefundReturn/Junctions/IssueRefundJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Junctions/IssueRefundJunction.cs
using Shopfront.Payments;
using Shopfront.Trains.RefundReturn.Models;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.RefundReturn.Junctions;

// Gives the money back through the payment provider, against the order's charge.
internal sealed class IssueRefundJunction(IRefundProvider payments)
    : EffectJunction<(RefundCase Refund, RefundAmount Amount), RefundOutcome>
{
    public override async Task<RefundOutcome> Run((RefundCase Refund, RefundAmount Amount) input)
    {
        var refundId = await payments
            .Refund(input.Refund.TransactionId, input.Amount.Amount, CancellationToken)
            .ConfigureAwait(false);
        return new RefundOutcome(
            input.Refund.OrderId,
            input.Refund.CustomerId,
            input.Amount.Amount,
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

> [Decide](/docs/sdk-reference/train-methods/decide) | [Switch](/docs/sdk-reference/train-methods/switch) | [Gate](/docs/sdk-reference/train-methods/gate) | [Checkpoint](/docs/sdk-reference/train-methods/checkpoint) | [Checkpoints and branches](/docs/core/checkpoints-and-branches)

---

Next: [16.4 Schedule it](/docs/book/refunding-a-return/schedule-it)
