---
title: Trax.Mediator.Testing
description: "Reference for Trax.Mediator.Testing: TrainTestHost, a train test's container in one statement, and the guard that every train has its own interface."
type: reference
area: testing
package: Trax.Mediator.Testing
namespace: Trax.Mediator.Testing
source:
  - Trax.Mediator/src/Trax.Mediator.Testing/TrainGuards.cs
  - Trax.Mediator/src/Trax.Mediator.Testing/TrainGuardFixture.cs
  - Trax.Mediator/src/Trax.Mediator.Testing/TrainTestHost.cs
  - Trax.Mediator/src/Trax.Mediator.Testing/TrainTestHostBuilder.cs
parent: Testing
grand_parent: SDK Reference
nav_order: 3
---

# Trax.Mediator.Testing

Test support for trains: `TrainTestHost`, which builds the container a train test runs in, and one guard, that every train has its own train interface, as a checker returning a [GuardResult](/docs/sdk-reference/testing/core-testing#guardresult) and as an NUnit fixture. It depends on Trax.Core.Testing, Trax.Mediator, Trax.Effect.Data.InMemory and Trax.Effect.Provider.Parameter.

## Signatures

```csharp fragment
namespace Trax.Mediator.Testing;

public sealed class TrainTestHost : IAsyncDisposable
{
    public static TrainTestHostBuilder For<TTrain>(Action<IServiceCollection>? services = null) where TTrain : class;
    public IServiceProvider Services { get; }
    public ITrainBus Bus { get; }
    public ValueTask DisposeAsync();
}

public sealed class TrainTestHostBuilder
{
    public TrainTestHostBuilder Effects(Func<TraxEffectBuilder, TraxEffectBuilder> effects);
    public TrainTestHostBuilder Configure(Action<IServiceCollection> services);
    public TrainTestHost Build();
}

public static class TrainGuards
{
    public static GuardResult EveryTrainHasInterface(IEnumerable<Assembly> assemblies);
}

[TestFixture]
public abstract class TrainGuardFixture
{
    protected abstract IReadOnlyList<Assembly> TrainAssemblies { get; }

    [Test] public void Every_train_has_a_companion_interface();
}
```

## Members

### TrainTestHost

| Member | Description |
|--------|-------------|
| `TrainTestHost.For<TTrain>(services)` | Starts a host for the train whose interface is `TTrain`. The mediator scans `TTrain`'s assembly for trains. `services` registers what the trains need (the app's own extension, fakes) before Trax is added. |
| `Effects(effects)` | Replaces the effects, which are `UseInMemory().SaveTrainParameters()` by default: in-memory data, with each run's input and output saved, so a test can read the run back. |
| `Configure(services)` | Registers more after Trax, so these registrations win over Trax's. Each call adds one, and they run in the order they were added. |
| `Build()` | Builds the container: logging, `services`, `AddTrax(trax => trax.AddEffects(effects).AddMediator(m => m.ScanAssemblies(assembly).AllowMissingAuthorizationService()))`, then each `Configure`. Then it runs the host's startup checks, so what the host would refuse to start fails here with the host's message. A second `Build()` throws `InvalidOperationException`. |
| `Bus` | The container's `ITrainBus`, from one scope the host keeps until it is disposed, since the bus is scoped. |
| `Services` | The container. It validates scopes, so a scoped service is read from a scope the test creates with `CreateAsyncScope()`. |
| `DisposeAsync()` | Disposes the bus's scope, then the container. |

`Build()` refuses what the host refuses at startup:

| Wrong | `Build()` throws |
|---|---|
| The chain of `TTrain` cannot run: a junction needs something neither Memory nor the container holds, a step names a type that is not a junction, and the rest of the [startup chain check](/docs/core/startup-chain-check) | `TrainException`, `1 of 1 registered trains cannot run:` and a line per fault |
| A registration cannot be built, or a singleton captures a scoped service | `AggregateException`, from the container, which validates scopes and every registration as a Development host's does |
| Any other `ITraxStartupCheck` the test's registrations add | that check's refusal, as [`TraxCheck.RunAsync`](/docs/sdk-reference/configuration/trax-check) runs them |

The chain check reads `TTrain`'s chain only. The container is wired for the train under test, and the other trains
of its assembly need what their own tests register; the host's start, or `--trax-check`, reads them all.

The bus authorizes nothing, and the API host that authorizes registers its own `ITrainAuthorizationService`, so a
`[TraxAuthorize]` train runs here with no API registered. A test that registers one gets it enforced.

A caller for the run, the signed-in user a train reads through `TraxPrincipal` or `TraxCaller`, comes from `As(user, roles)` in [Trax.Api.GraphQL.Testing](/docs/sdk-reference/testing/graphql-testing#a-trains-caller), which registers it once, as an authenticated request would carry it.

### TrainGuards

| Member | Description |
|--------|-------------|
| `EveryTrainHasInterface(assemblies)` | Checks every train in the assemblies: a concrete class that derives from `ServiceTrain<,>` or implements `IServiceTrain<,>` directly. Each needs exactly one most-derived, non-generic interface deriving `IServiceTrain<TIn, TOut>`; its `FullName` is the train's canonical name. Flags a train with no such interface, and a train with two of which neither extends the other, which the train registry refuses. `Inspected` is the number of trains found. |
| `TrainAssemblies` | The assemblies whose trains `TrainGuardFixture` checks. Abstract, so a subclass supplies it. |
| `Every_train_has_a_companion_interface` | Runs `EveryTrainHasInterface(TrainAssemblies)`. Fails when the assemblies hold no train, then on any offender. |

The rule is the one the train registry applies when it scans; the interface is conventionally named `I{Name}`, but any name passes.

## Examples

A train test's container, built in one statement, and a run through the bus:

```csharp fragment
[Test]
public async Task PlaceOrder_InStock_StoresTheOrder()
{
    await using var host = TrainTestHost
        .For<IPlaceOrderTrain>(services => services.AddShopfront(TestDatabase.ConnectionString))
        .As("ada", Roles.Customer)
        .Build();

    var output = await host.Bus.RunAsync<PlaceOrderOutput>(new PlaceOrderInput { /* ... */ });
}
```

The guard as a checker:

```csharp compile
using Trax.Mediator.Testing;

var result = TrainGuards.EveryTrainHasInterface([typeof(Program).Assembly]);

if (!result.Passed)
    throw new InvalidOperationException(result.FailureMessage);
```

The fixture, subclassed in an NUnit test project:

```csharp fragment
[TestFixture]
public sealed class TrainGuards : TrainGuardFixture
{
    protected override IReadOnlyList<Assembly> TrainAssemblies => [typeof(MyAssemblyMarker).Assembly];
}
```

## See also

- [Architecture Guards](/docs/reference/architecture-guards)
- [TraxCheck](/docs/sdk-reference/configuration/trax-check), the same checks for the whole host, from the command line
- [ServiceTrain](/docs/sdk-reference/trains-and-junctions/service-train), and why a train is resolved through its interface
