---
title: "12.5 The machine"
description: "Chapter 12 of the Trax book, section 5: The machine."
type: tutorial
area: general
parent: "12. Checkout is a state machine"
grand_parent: The Trax book
nav_order: 5
snippet_context: none
follows: book/checkout-is-a-state-machine/states-events-and-context
---

# 12.5 The machine

`Shopfront.Core/Machines/Checkout/CheckoutMachine.cs`:

```csharp compile=app file=Shopfront.Core/Machines/Checkout/CheckoutMachine.cs
using System.Text.Json.Nodes;
using Shopfront.Auth;
using Shopfront.Machines.Checkout.Models;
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

    // Placing the order, and the cart left too long.
    private static void OrderStates(IMachineBuilder<CheckoutState, CheckoutTrigger> m)
    {
        m.In(CheckoutState.Placing);

        m.In(CheckoutState.Abandoned)
            .On(CheckoutTrigger.StartOver)
            .AnyAuthenticated()
            .Reduce(Reset())
            .To(CheckoutState.Cart);
    }

    // The inputs the differential corpus is generated from.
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
        );
    }
}
```

From the top:

- **`Id("checkout")`** names the machine. It names the GraphQL field, the stored instances and every
  file generated from it. **`Version(1)`** is stamped on every stored instance. A change that leaves
  stored instances unreadable, such as a context field renamed, bumps it, and says with
  `MigrateFrom` how to read the old ones.
- **`Context<CheckoutContext>()`** says what the context holds, in every state that does not name
  a context of its own.
- **`Start<CheckoutStart>`** says who may start a checkout: a customer. A started checkout belongs to
  whoever started it.
- **`Get`, `Watch` and `Discard`** say who may read it, follow it and throw it away: its owner and
  nobody else. The host refuses to serve a machine that leaves any of them, or any event, without
  a rule, and refuses one looser than the owner for the three reads.
- **`In(state)`** opens a state. The three methods below `Configure` only split it into parts.
- **`After(TimeSpan.FromHours(2)).GoTo(...)`** is a timer. A cart left alone for two hours moves to
  `Abandoned`. Every entry to `Cart` restarts it, so each `SetLines` buys the customer another two
  hours. The server fires it, with or without anyone watching.
- **`On(trigger)`** opens an event, and what follows is its rule, its input, its guard, its
  reduction and its target:
  - **`AnyAuthenticated()`** or **`Requires(Roles.Customer)`** is who may send it. Only placing the
    order needs the customer role. Every state a role-gated event enters is reserved, kept from
    being discarded or expiring, so the cart's own events need only a signed-in owner.
  - **`When(rule).Because(text)`** is a guard: the event is refused, with that text, unless the
    rule holds. Rules are data, `Field`, `Input`, `All`, not code, so the server can export them.
  - **`Reduce(SetFromInput(...))`** writes the input's field of the same name into the context.
    `Reset()` empties it; `Keep()` leaves it as it is.
- **`Differential`** lists sample inputs the definition is checked with. `SamplesFromRules()`
  adds the inputs each guard implies, one on each side of it, so only what no rule says is written
  out. The answers to them, the corpus, are generated below and embedded in the library, where the
  machine reads them to check itself.

`SetLines` replaces the whole cart. There is no rule for "add one line": the browser keeps the cart
and sends it entire, which keeps the machine to rules the server can export and check, with no
code of its own.

## SDK Reference

> [Machine](/docs/sdk-reference/statemachine-api/machine) | [Rules](/docs/sdk-reference/statemachine-api/rules) | [AddStateMachines](/docs/sdk-reference/statemachine-api/add-state-machines) | [Machines over GraphQL](/docs/sdk-reference/graphql-api/machines) | [UsePersistedOperations](/docs/sdk-reference/persisted-operations/use-persisted-operations) | [trax CLI](/docs/reference/cli)

---

Next: [12.6 Serve it](/docs/book/checkout-is-a-state-machine/serve-it)
