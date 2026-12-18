---
title: "21.2 The approval train"
description: "Chapter 21 of the Trax book, section 2: a return staff accept is refunded by a train of its own."
type: tutorial
area: general
parent: "21. Staff decide returns"
grand_parent: The Trax book
nav_order: 2
snippet_context: none
follows: book/staff-decide-returns/staff-in-the-features
---

# 21.2 The approval train

`Refunding` runs `IApproveReturnTrain`. It takes the same input as the check and gives the same
output, so it can reuse the check's last junction: the one that schedules the refund
([chapter 16](/docs/book/refunding-a-return/schedule-it)). Its first junction is the decision staff
already made.

`Shopfront.Core/Trains/ApproveReturn/IApproveReturnTrain.cs`:

```csharp compile=app file=Shopfront.Core/Trains/ApproveReturn/IApproveReturnTrain.cs
using Shopfront.Trains.ReturnOrder;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.ApproveReturn;

public interface IApproveReturnTrain : IServiceTrain<ReturnOrderInput, ReturnOrderOutput>;
```

`Shopfront.Core/Trains/ApproveReturn/Junctions/StaffAcceptedJunction.cs`:

```csharp compile=app file=Shopfront.Core/Trains/ApproveReturn/Junctions/StaffAcceptedJunction.cs
using Shopfront.Trains.ReturnOrder;
using Trax.Effect.Services.EffectJunction;

namespace Shopfront.Trains.ApproveReturn.Junctions;

// Staff accepted the return: it is refunded with no check of its own.
internal sealed class StaffAcceptedJunction : EffectJunction<ReturnOrderInput, ReturnOrderOutput>
{
    public override Task<ReturnOrderOutput> Run(ReturnOrderInput input) =>
        Task.FromResult(new ReturnOrderOutput(Accepted: true));
}
```

`Shopfront.Core/Trains/ApproveReturn/ApproveReturnTrain.cs`:

```csharp compile=app file=Shopfront.Core/Trains/ApproveReturn/ApproveReturnTrain.cs
using Shopfront.Auth;
using Shopfront.Trains.ApproveReturn.Junctions;
using Shopfront.Trains.ReturnOrder;
using Shopfront.Trains.ReturnOrder.Junctions;
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.ApproveReturn;

// Run by a return's Refunding state, which staff put it in when they accept a return the check
// could not decide. It refunds as the check's acceptance does; the run acts for the return's owner.
[TraxAuthorize(Roles = Roles.Staff)]
public class ApproveReturnTrain
    : ServiceTrain<ReturnOrderInput, ReturnOrderOutput>,
        IApproveReturnTrain
{
    protected override Task<Either<Exception, ReturnOrderOutput>> Junctions() =>
        Chain<StaffAcceptedJunction>().Chain<ScheduleRefundJunction>().Resolve();
}
```

The train requires the `Staff` role. The hub checks that at startup against every trigger that
enters `Refunding`: `Accept` is guarded to staff, so the machine may invoke it. A rule that let a
customer accept would stop the hub, naming the trigger.

The run acts for the return's owner, as the check's run does, so the refund is Ada's and the
order it reads is hers.

## SDK Reference

> [Invoking trains](/docs/statemachine/invoking-trains) | [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize)

---

Next: [21.3 The staff page](/docs/book/staff-decide-returns/the-staff-page)
