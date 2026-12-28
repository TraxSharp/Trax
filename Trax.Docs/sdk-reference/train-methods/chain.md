---
title: Chain
description: "Reference for Chain, which runs a junction or an inline step on input from Memory and stores its output: each overload, its behaviour and failures."
type: reference
area: trains
package: Trax.Core
namespace:
  - Trax.Core.Train
  - Trax.Core.Monad
source:
  - Trax.Core/src/Trax.Core/Train/Train.cs
  - Trax.Core/src/Trax.Core/Monad/Monad.Chain.cs
  - Trax.Core/src/Trax.Core/Monad/Monad.Bound.cs
parent: Train Methods
grand_parent: SDK Reference
nav_order: 1
---

# Chain

Runs a junction, taking its input from Memory and storing its output back in Memory. When an earlier step has failed, the junction is skipped and the failure passes on. The step can also be written inline, as a named lambda, or as a class with its own `Run` method and no junction base class; both are covered below. Every overload is a protected method on `Train<TInput, TReturn>`, and a public method of the same shape on [MonadTask](/docs/sdk-reference/trains-and-junctions/monad-task) and `Monad`, so calls continue fluently. A chain always ends in [Resolve](/docs/sdk-reference/train-methods/resolve).

## Signatures

```csharp fragment
// Train<TInput, TReturn>; MonadTask<TInput, TReturn> and Monad<TInput, TReturn> have the same, public
protected MonadTask<TInput, TReturn> Chain(string name, Delegate step);

protected MonadTask<TInput, TReturn> Chain<TJunction>()
    where TJunction : class;

protected MonadTask<TInput, TReturn> Chain<TJunction>(TJunction instance)
    where TJunction : class;

protected MonadTask<TInput, TReturn> Chain<TJunction, TIn, TOut>()
    where TJunction : IJunction<TIn, TOut>, new();

protected MonadTask<TInput, TReturn> Chain<TJunction, TIn, TOut>(TJunction junction)
    where TJunction : IJunction<TIn, TOut>;

protected MonadTask<TInput, TReturn> Chain<TJunction, TIn>()
    where TJunction : IJunction<TIn, Unit>, new();

protected MonadTask<TInput, TReturn> Chain<TJunction, TIn>(TJunction junction)
    where TJunction : IJunction<TIn, Unit>;
```

## Parameters

| Parameter | Description |
|-----------|-------------|
| `name` | An inline step's name, such as `"RefundInFull"`: letters, digits and underscores, starting with a letter or underscore, and not the name of a kind of step (`Resolve`, `Parallel` and the rest). The step is numbered, recorded and reported under it. |
| `step` | An inline step: a lambda or a static method. Its parameters are what it reads and its return value is what it adds to Memory. |
| `TJunction` | The junction type. For `Chain<TJunction>()`, it implements `IJunction<TIn, TOut>` for some `TIn` and `TOut`, found by reflection, or it is a class with one public `Run` method and no junction base (see [A class with its own Run](#a-class-with-its-own-run)). |
| `TIn`, `TOut` | The explicit-type overloads state the input and output types instead of discovering them, for a junction that implements `IJunction<,>` more than once. The two-parameter form's output is `Unit`. |
| `instance`, `junction` | A junction already built, which the chain runs as it is |

## Returns

`MonadTask<TInput, TReturn>`, the next link of the chain.

## Behavior

1. If an earlier step has failed, the junction is skipped. Nothing is built for it: the junction, its constructor arguments and its input are not resolved.
2. `Chain<TJunction>()` builds the junction through its single public constructor, each parameter taken from Memory by type and then from the container. The parameterless explicit-type forms construct it with `new()`. An instance is used as it is.
3. The junction's input is taken from Memory by type. A tuple input is assembled from Memory alone.
4. The junction runs on the railway (see [Junction](/docs/sdk-reference/trains-and-junctions/junction#behavior)).
5. On success, the output is stored in Memory under its type; a tuple output is stored as its elements. On failure, the exception is kept and every later step is skipped.

### Inline steps

`Chain(name, step)` runs `step` as a step of the chain, without a junction class.

1. Each parameter is found the way a junction's constructor argument is: in Memory by its type, then in the container. A tuple parameter is assembled from Memory alone. A `CancellationToken` parameter gets the step's token, the run's or, inside a `Parallel` branch, the branch's.
2. What `step` returns is stored in Memory under its type, as a junction's output is: a value, or the result of a `Task<T>` or `ValueTask<T>`. A step that returns nothing (`void`, `Task`, `ValueTask`) adds nothing; Memory keeps its `Unit`.
3. In a `ServiceTrain` the step runs as an `EffectJunction` named `name`, so it has junction metadata, junction events, progress and logging like a junction class, and an output type with a `[TraxSensitive]` member is masked wherever the junction logger writes it.
4. The chain's graph and the startup check show it as a node named `name`, reading its parameters (one type, or a tuple of several) and producing its return type. The startup check checks each parameter is in Memory or the container, as it checks a junction's input.

A step may read only its parameters. A lambda that captures a local, a parameter or the train (through `this` or a member of it), or an instance method handed as `step`, is refused when the chain is read, and with Trax.Effect the analyzer it ships reports it at the line as `TRAX001`. A chain is read once and run many times, so a captured value would be the declaration's, not the run's.

### A class with its own Run

`Chain<TJunction>()` also accepts a class that implements no `IJunction<,>` and has exactly one public instance method named `Run`. Trax builds the class through its single public constructor, as it builds a junction, then binds `Run`'s parameters as an inline step's: each from Memory or the container, a `CancellationToken` from the step. `Run` may return its output directly or as a `Task<T>` or `ValueTask<T>`. The step is named after the class, and in a `ServiceTrain` it is recorded as an `EffectJunction` of that name. Several inputs are separate parameters, so the class needs no tuple base type.

Each junction is awaited with `ConfigureAwait(false)` and nothing blocks on it, so a chain runs under a single-threaded `SynchronizationContext` (Blazor Server, WPF, WinForms) without deadlocking.

| Condition | Result |
|-----------|--------|
| `TJunction` has more or fewer than one public constructor, is abstract, or is an interface | Refused when the chain is read, so the [startup check](/docs/core/trains-and-junctions#the-host-checks-every-chain-before-it-serves-traffic) stops the host; outside a host the run fails with a `TrainException` naming the junction and its constructor count. An instance is not checked. |
| A constructor argument or the input is in neither Memory nor the container | The run fails with a `TrainException` naming the junction, the train and the type: `Junction 'ClockJunction' (train 'ScheduleTrain') needs 'IClock' as a constructor argument, but nothing earlier in the chain produced one and it is not registered in the container. Register it, pass one with AddServices, or chain a junction that outputs it first.` (an interface, on a train with a container; the advice differs for a class or a plain `Train`) On a host with the startup check, a missing constructor argument stops the host instead. |
| The junction's constructor throws | The run fails with that exception |
| An inline step captures state, its name is not a name, two different steps share a name, or a step takes a parameter by reference or more than seven besides its token | Refused when the chain is read; outside a host the run fails with a `TrainException` saying why |
| A class passed to `Chain<TJunction>()` has more than one public `Run` method | Refused when the chain is read; the run fails with a `TrainException` |
| An inline step's parameter is in neither Memory nor the container | The run fails with a `TrainException`: `Step 'Convert' (train 'PricingTrain') needs 'IRates' as a parameter, but nothing earlier in the chain produced one and it is not registered in the container. ...` On a host with the startup check, the host does not start. |
| An inline step, or a bound `Run`, returns null | The run fails, naming the step, unless the declared return type is nullable |
| An inline step throws | The run fails with that exception; its `TrainExceptionData.Junction` is the step's name |

## Examples

```csharp compile
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

public class PlaceOrderTrain : ServiceTrain<OrderInput, OrderResult>
{
    protected override Task<Either<Exception, OrderResult>> Junctions() =>
        Chain<ValidateOrder>().Chain<ProcessPayment>().Resolve();
}
```

A junction built before the chain runs it:

```csharp compile
using Trax.Core.Functional;
using Trax.Core.Train;

public class PreviewOrderTrain : Train<OrderDetails, OrderResult>
{
    protected override Task<Either<Exception, OrderResult>> Junctions() =>
        Chain(new ProcessOrder()).Resolve();
}
```

Two inline steps, the second reading the first's output and a service from the container:

```csharp compile
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

public class QuickOrderTrain : ServiceTrain<OrderInput, OrderResult>
{
    protected override Task<Either<Exception, OrderResult>> Junctions() =>
        Chain("Validate", (OrderInput o) => new ValidatedOrder(o.OrderId, o.Details.Quantity))
            .Chain(
                "Charge",
                async (ValidatedOrder order, IPaymentGateway gateway, CancellationToken ct) =>
                    new OrderResult(await gateway.Charge(order.OrderId, ct).ConfigureAwait(false))
            )
            .Resolve();
}
```

A class with its own `Run`, reading two values from Memory:

```csharp compile
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

public sealed class Charge(IPaymentGateway gateway)
{
    public async Task<OrderResult> Run(
        OrderInput input,
        ValidatedOrder order,
        CancellationToken ct
    ) => new(await gateway.Charge(input.OrderId + "/" + order.OrderId, ct).ConfigureAwait(false));
}

public class ChargeOrderTrain : ServiceTrain<OrderInput, OrderResult>
{
    protected override Task<Either<Exception, OrderResult>> Junctions() =>
        Chain<ValidateOrder>().Chain<Charge>().Resolve();
}
```

## See also

- [IChain](/docs/sdk-reference/train-methods/i-chain), which resolves the junction by its interface
- [ShortCircuit](/docs/sdk-reference/train-methods/short-circuit)
- [Memory](/docs/core/memory), how values are found by type, tuples included
