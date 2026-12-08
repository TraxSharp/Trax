---
title: Leave a state after a delay
description: "How to give a state machine's state a timer with After and GoTo: abandon a cart after two hours, show dueAt, and what a machine with a timer may not declare."
type: how-to
area: machines
nav_order: 7
---

# Leave a state after a delay

A state can have one timer: once an instance has been in the state for a set time, the server moves it on. A cart
left alone becomes an abandoned cart, a hold that nobody confirms runs out. The server fires the timer, whether or
not anyone is watching the instance, and every client that watches it sees the move through its push.

The builder methods are on [Machine](/docs/sdk-reference/statemachine-api/machine#rules-start-reads-and-timers).

## Abandon a cart after two hours

1. Open the state, give it its context, then call `After(...)` and `GoTo(...)` before the state's events. The timer
   belongs to the state, not to an event.

   ```csharp compile=cart
   using System.Text.Json.Nodes;
   using Trax.StateMachine;
   using Trax.StateMachine.Persistence;
   using static Trax.StateMachine.Rules;

   public enum CartState
   {
       Cart,
       Abandoned,
   }

   public enum CartTrigger
   {
       SetLines,
       StartOver,
   }

   public sealed record CartStart;

   public sealed record CartContext
   {
       public List<string> Lines { get; init; } = [];
   }

   public sealed record LinesInput
   {
       public List<string> Lines { get; init; } = [];
   }

   public sealed class CartMachine : Machine<CartState, CartTrigger>
   {
       protected override void Configure(IMachineBuilder<CartState, CartTrigger> m)
       {
           m.Id("cart")
               .Version(1)
               .StartsAt(CartState.Cart, () => new JsonObject())
               .Start<CartStart>(start => start.Reduce(Keep()).AnyAuthenticated())
               .Get(read => read.OwnerOnly())
               .Watch(read => read.OwnerOnly())
               .Discard(read => read.OwnerOnly());

           m.In(CartState.Cart)
               .Context<CartContext>()
               .After(TimeSpan.FromHours(2))
               .GoTo(CartState.Abandoned)
               .On(CartTrigger.SetLines)
               .AnyAuthenticated()
               .WithInput<LinesInput>()
               .Reduce(Set((CartContext c) => c.Lines).FromInput((LinesInput i) => i.Lines))
               .To(CartState.Cart);

           m.In(CartState.Abandoned)
               .Context<CartContext>()
               .On(CartTrigger.StartOver)
               .AnyAuthenticated()
               .Reduce(Reset())
               .To(CartState.Cart);
       }
   }
   ```

2. Serve the machine as any other ([Author and serve a machine](/docs/statemachine/authoring)). Nothing else is
   registered for the timer: every host that registers the machine fires its due timers.

What the timer does:

- **It starts on every entry to the state**, a self-transition included. Each `SetLines` above moves `Cart` to
  `Cart`, so each one gives the customer another two hours. Leaving the state cancels it.
- **It carries the context unchanged.** A timer has no reduction and no input. `Abandoned` above keeps the cart's
  lines, so `StartOver` can decide what to keep.
- **Its trigger is `<State>.after`**, here `Cart.after`. It is the server's own: no client can send it, and it takes
  no rule.

## Show when it fires

Every answer about an instance carries `dueAt`, when the current state's timer fires, or null when the state has none:
`start`, `get`, each event and the push. Show it, and never fire it from the client: the server makes the move and
pushes it.

```graphql
mutation {
  machines {
    cart {
      start(requestId: "r-1") { id state dueAt }
    }
  }
}
```

```json
{ "data": { "machines": { "cart": { "start": { "id": "687a7aaa-...", "state": "Cart", "dueAt": "2026-12-08T16:46:29.565Z" } } } } }
```

`dueAt` is set from the database's clock in the same write that enters the state. A retried request whose result
the instance has moved past since answers `dueAtKnown: false` and no `dueAt`: keep the value you showed before.
[Drive a machine instance from React](/docs/statemachine/drive-a-machine-instance-from-react) shows the hook that does
this for you.

## Read the delay from the context

When the delay belongs to the instance, such as a hold whose length the customer chose, read it from a context field
and bound it:

```csharp compile
using Trax.StateMachine;

public enum HoldState
{
    Held,
    Released,
}

public enum HoldTrigger
{
    Confirm,
}

public sealed record HoldContext
{
    public TimeSpan? HoldFor { get; init; }
}

public static class HoldTimer
{
    public static void Declare(IMachineBuilder<HoldState, HoldTrigger> m) =>
        m.In(HoldState.Held)
            .Context<HoldContext>()
            .After((HoldContext c) => c.HoldFor, TimeSpan.FromMinutes(1), TimeSpan.FromDays(7))
            .GoTo(HoldState.Released);
}
```

The field holds an ISO-8601 duration (`"PT15M"`), which the typed GraphQL surface reads and writes as a `TimeSpan`.
It is read once, when the state is entered. Entering with the field missing, not such a duration, or outside the
bounds is refused as `INVALID_INPUT`, so the instance never sits in the state without a timer.

## What refuses to build

`Build()` refuses a machine whose timers cannot work as declared, and names the state:

| Declared | Why |
|---|---|
| Two timers on one state | A state has at most one. |
| A timer back into its own state | It would restart itself forever. Use an event to stay. |
| Timers that go round in a loop no event breaks | The instance would never stop moving. |
| A timer into an effect's target, or into an invoked train's outcome target | Those states are entered only with the server's record of what ran. |
| A fixed delay that is not positive, or longer than 366 days (`MachineTimers.MaxDuration`) | |
| Bounds whose minimum is not positive, is above the maximum, or whose maximum is above the cap | |
| A duration field the state's context does not have, that is not `TimeSpan?`, or that is `[TraxSensitive]` | The deadline is exported and shown. |

A host also refuses to start a user-owned machine whose timer enters a state that invokes a train: nobody is present
to authorize the run. Use a system-owned machine for that, or an event the user sends.

## Test it

In a feature file, `When 2 hours pass` moves the clock, and a timer that falls due fires
([Feature files](/docs/reference/feature-files)).

## SDK Reference

> [Machine](/docs/sdk-reference/statemachine-api/machine) | [AddStateMachines](/docs/sdk-reference/statemachine-api/add-state-machines) | [Machines root](/docs/sdk-reference/graphql-api/machines)
