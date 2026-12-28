---
title: "13.4 The checkout invokes and spawns"
description: "Chapter 13 of the Trax book, section 4: The checkout invokes and spawns."
type: tutorial
area: general
parent: "13. The machine places the order"
grand_parent: The Trax book
nav_order: 4
snippet_context: none
follows: book/the-machine-places-the-order/the-parcel
---

# 13.4 The checkout invokes and spawns

A checkout keeps what it gathered after the order is placed, and each later state adds to it: a
placed checkout holds the order the run created as well, and a shipping one the parcel it is
waiting on. A state's context lists every field it holds, so each repeats the ones before it.

`Placing` gets a context of its own too, though it adds nothing. The run's input is taken from the
context field by field, and `PlaceOrderInput`'s lines and payment token may not be null, while in
`CheckoutContext` they may: in `Cart` they are not there yet. Trax refuses to hand a field that may
be null to one that may not. In `Placing` both are always there, since the guards on the way in
saw to it, so its context says so.

`Shopfront.Core/Machines/Checkout/PlacingContext.cs`:

```csharp compile=app file=Shopfront.Core/Machines/Checkout/PlacingContext.cs
using Shopfront.Machines.Checkout.Models;

namespace Shopfront.Machines.Checkout;

// What a checkout holds while its order is placed: a cart and a way to pay, always.
public sealed record PlacingContext
{
    public IReadOnlyList<CartLine> Lines { get; init; } = [];
    public string? Address { get; init; }
    public string PaymentToken { get; init; } = "";
}
```

`Shopfront.Core/Machines/Checkout/PlacedContext.cs`:

```csharp compile=app file=Shopfront.Core/Machines/Checkout/PlacedContext.cs
using Shopfront.Machines.Checkout.Models;

namespace Shopfront.Machines.Checkout;

public sealed record PlacedContext
{
    public IReadOnlyList<CartLine>? Lines { get; init; }
    public string? Address { get; init; }
    public string? PaymentToken { get; init; }
    public Guid? OrderId { get; init; }
}
```

`Shopfront.Core/Machines/Checkout/ShippingContext.cs`:

```csharp compile=app file=Shopfront.Core/Machines/Checkout/ShippingContext.cs
using Shopfront.Machines.Checkout.Models;

namespace Shopfront.Machines.Checkout;

public sealed record ShippingContext
{
    public IReadOnlyList<CartLine>? Lines { get; init; }
    public string? Address { get; init; }
    public string? PaymentToken { get; init; }
    public Guid? OrderId { get; init; }
    public Guid? ParcelId { get; init; }
}
```

`Shopfront.Core/Machines/Checkout/CheckoutState.cs`:

```csharp compile=app file=Shopfront.Core/Machines/Checkout/CheckoutState.cs
namespace Shopfront.Machines.Checkout;

public enum CheckoutState
{
    Cart,
    Address,
    Payment,
    Placing,
    Placed,
    Failed,
    Shipping,
    Delivered,
    Abandoned,
}
```

`Shopfront.Core/Machines/Checkout/CheckoutTrigger.cs`:

```csharp compile=app file=Shopfront.Core/Machines/Checkout/CheckoutTrigger.cs
namespace Shopfront.Machines.Checkout;

public enum CheckoutTrigger
{
    SetLines,
    SetAddress,
    Back,
    ChoosePayment,
    PlaceOrder,
    Retry,
    Track,
    StartOver,
}
```

`Shopfront.Core/Machines/Checkout/CheckoutMachine.cs`:

```csharp compile=app file=Shopfront.Core/Machines/Checkout/CheckoutMachine.cs
using System.Text.Json.Nodes;
using Shopfront.Auth;
using Shopfront.Machines.Checkout.Models;
using Shopfront.Machines.Parcel;
using Shopfront.Machines.Parcel.Models;
using Shopfront.Trains.PlaceOrder;
using Trax.Effect.Attributes;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;
using static Trax.StateMachine.Rules;

namespace Shopfront.Machines.Checkout;

[TraxMachine]
public sealed class CheckoutMachine : Machine<CheckoutState, CheckoutTrigger>
{
    private static readonly Rule HasLines = Field((CheckoutContext c) => c.Lines).CountAtLeast(1);

    protected override void Configure(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        m.Id("checkout")
            .Version(1)
            .StartsAt(CheckoutState.Cart, () => new JsonObject())
            .Context<CheckoutContext>()
            .Start<CheckoutStart>(start => start.Reduce(Keep()).Requires(Roles.Customer))
            .Get(read => read.OwnerOnly())
            .Watch(read => read.OwnerOnly())
            .Discard(read => read.OwnerOnly());

        ShoppingStates(m);
        OrderStates(m);
        DifferentialSamples(m);
    }

    // Filling the cart, giving the address and choosing how to pay.
    private static void ShoppingStates(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        m.In(CheckoutState.Cart)
            .After(TimeSpan.FromHours(2))
            .GoTo(CheckoutState.Abandoned)
            .On(CheckoutTrigger.SetLines)
            .AnyAuthenticated()
            .WithInput<LinesInput>()
            .Reduce(SetFromInput((CheckoutContext c) => c.Lines))
            .To(CheckoutState.Cart)
            .On(CheckoutTrigger.SetAddress)
            .AnyAuthenticated()
            .WithInput<AddressInput>()
            .When(All(HasLines, Input((AddressInput i) => i.Address).NonEmpty()))
            .Because("Put something in the cart and give an address to send it to.")
            .Reduce(SetFromInput((CheckoutContext c) => c.Address))
            .To(CheckoutState.Address);

        m.In(CheckoutState.Address)
            .On(CheckoutTrigger.Back)
            .AnyAuthenticated()
            .To(CheckoutState.Cart)
            .On(CheckoutTrigger.ChoosePayment)
            .AnyAuthenticated()
            .WithInput<PaymentInput>()
            .When(Input((PaymentInput i) => i.PaymentToken).NonEmpty())
            .Because("Choose how to pay.")
            .Reduce(SetFromInput((CheckoutContext c) => c.PaymentToken))
            .To(CheckoutState.Payment);

        m.In(CheckoutState.Payment)
            .On(CheckoutTrigger.Back)
            .AnyAuthenticated()
            .To(CheckoutState.Address)
            .On(CheckoutTrigger.PlaceOrder)
            .Requires(Roles.Customer)
            .To(CheckoutState.Placing);
    }

    // Placing the order and what follows it, and the cart left too long.
    private static void OrderStates(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        // Entering Placing runs PlaceOrder with what the checkout gathered, and its end moves the checkout.
        m.In(CheckoutState.Placing)
            .Context<PlacingContext>()
            .Invokes<IPlaceOrderTrain>()
            .Takes((PlacingContext c) => c.Lines, c => c.PaymentToken)
            .OnDone(CheckoutState.Placed, reduce: SetFromInput((PlacedContext c) => c.OrderId))
            .OnFailed(CheckoutState.Failed)
            .OnCancelled(CheckoutState.Failed);

        m.In(CheckoutState.Failed)
            .On(CheckoutTrigger.Retry)
            .Requires(Roles.Customer)
            .To(CheckoutState.Placing);

        m.In(CheckoutState.Placed)
            .Context<PlacedContext>()
            .On(CheckoutTrigger.Track)
            .AnyAuthenticated()
            .To(CheckoutState.Shipping);

        // Entering Shipping starts the parcel's machine, and its end moves the checkout.
        m.In(CheckoutState.Shipping)
            .Context<ShippingContext>()
            .Spawns<ParcelMachine, ShippingContext, ParcelResult>(c => c.ParcelId)
            .OnDone(CheckoutState.Delivered)
            .OnFailed(CheckoutState.Placed)
            .OnCancelled(CheckoutState.Placed);

        m.In(CheckoutState.Delivered).Context<ShippingContext>();

        m.In(CheckoutState.Abandoned)
            .On(CheckoutTrigger.StartOver)
            .AnyAuthenticated()
            .Reduce(Reset())
            .To(CheckoutState.Cart);
    }

    // The inputs and outcomes the differential corpus is generated from.
    private static void DifferentialSamples(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        m.Differential(d =>
            // A cart with something in it, which the derived samples do not give, and a
            // payment with no token at all; SamplesFromRules adds the rest.
            d.Sample(
                    CheckoutTrigger.SetLines,
                    new LinesInput { Lines = [new CartLine { Sku = "MUG", Quantity = 2 }] }
                )
                .EmptySample(CheckoutTrigger.ChoosePayment)
                .SamplesFromRules()
                .OutcomeSample(
                    CheckoutState.Placing,
                    new PlaceOrderOutput(
                        // 3179f9c4-07ba-4f64-ac64-e7026995cc89
                        new Guid(
                            0x3179f9c4,
                            0x07ba,
                            0x4f64,
                            0xac,
                            0x64,
                            0xe7,
                            0x02,
                            0x69,
                            0x95,
                            0xcc,
                            0x89
                        ),
                        24.00m,
                        "tx_sample"
                    )
                )
        );
    }
}
```

What is new:

- **`Invokes<IPlaceOrderTrain>()`** runs `PlaceOrder` every time the checkout enters `Placing`.
  **`Takes(...)`** builds its input from the context on the server: each named field goes to the
  input field of the same name, so the cart's lines become the order's lines. The machine will not
  build if a field is missing on either side or the types disagree.
- **`OnDone`, `OnFailed`, `OnCancelled`** are where each ending goes. `OnDone` also writes the order's
  id into `Placed`'s context, from the run's output, with the same `SetFromInput` the events use. Only an outcome can enter these states; an
  event that tried would be refused when the machine is built.
- **The roles.** `PlaceOrder` admits only customers. Every event that enters `Placing`, here
  `PlaceOrder` and `Retry`, must require at least that, or the host refuses to start: a checkout may
  never place an order its owner could not place themselves. When the event is sent, the sender is
  checked against the train's `[TraxAuthorize]` too.
- **`Retry`** is how a failed checkout is tried again. Trax never retries an invoked run on its own,
  because the checkout, not the scheduler, decides what happens next.
- **`Track`** is an event, not an outcome. A checkout is owned by its customer, and on a machine a
  user owns, nothing the server does with nobody present (an outcome, a timer, a policy's trigger)
  may enter a state that starts a run or a child, since there would be no user to authorize it; the
  host refuses to start if one does. So the customer asks to follow the parcel. A machine declared
  `SystemOwned()` has no such rule. **`Spawns<ParcelMachine, ...>(c => c.ParcelId)`**
  starts the parcel on entry, writes its id into the context, and waits for it to end.

Neither process needs anything new. The worker runs the invoked `PlaceOrder`, and a run a machine
waits on has to be stoppable between junctions, which `RecordRuns` already gives it. The hub already
finds every machine in the library, the parcel included, and it is the hub that applies each
outcome when the worker's run ends.

Regenerate the definition and corpus, since the machine changed, and build again so the library
embeds them:

```bash
dotnet build Shopfront.Core
dotnet trax machine generate --assembly Shopfront.Core/bin/Debug/net10.0/Shopfront.Core.dll \
  --machine Shopfront.Machines.Checkout.CheckoutMachine \
  --ir-out machines/checkout --corpus-out machines/checkout
dotnet build
```

## SDK Reference

> [Invoke a train from a state](/docs/statemachine/invoking-trains) | [Invoked runs](/docs/statemachine/invoked-runs) | [Spawn a child machine](/docs/statemachine/spawning-child-machines) | [Machine](/docs/sdk-reference/statemachine-api/machine)

---

Next: [13.5 Place an order through checkout](/docs/book/the-machine-places-the-order/place-an-order-through-checkout)
