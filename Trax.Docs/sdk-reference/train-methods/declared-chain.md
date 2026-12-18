---
title: DeclaredChain
description: "Reference for DeclaredChain, ChainRecorder and ChainVerification.Verify, which read and check a train's declared chain without running any junction."
type: reference
area: trains
package: Trax.Core
namespace:
  - Trax.Core.Train
  - Trax.Core.Monad
  - Trax.Core.Exceptions
source:
  - Trax.Core/src/Trax.Core/Train/Train.cs
  - Trax.Core/src/Trax.Core/Monad/ChainStep.cs
  - Trax.Core/src/Trax.Core/Monad/ChainRecorder.cs
  - Trax.Core/src/Trax.Core/Monad/ChainStepKind.cs
  - Trax.Core/src/Trax.Core/Monad/ChainTrack.cs
  - Trax.Core/src/Trax.Core/Monad/ChainVerification.cs
  - Trax.Core/src/Trax.Core/Monad/ChainFault.cs
parent: Train Methods
grand_parent: SDK Reference
nav_order: 8
---

# DeclaredChain

Reads a train's declared chain without resolving or running any junction. The host's [startup chain check](/docs/core/trains-and-junctions#the-host-checks-every-chain-before-it-serves-traffic) calls it for every registered train, and `ChainVerification.Verify` checks the recording. A [ChainGraph](/docs/sdk-reference/train-methods/chain-graph) turns the recording into a graph with stable node ids.

## Signatures

```csharp fragment
// Train<TInput, TReturn>
public ChainRecorder DeclaredChain();
public bool IsDeclaringChain { get; }
```

```csharp fragment
namespace Trax.Core.Monad;

public sealed class ChainRecorder
{
    public IReadOnlyList<ChainStep> Steps { get; }
    public IReadOnlyList<string> Refusals { get; }
    public IReadOnlyList<ChainTrack> TracksAt(int stepIndex);
}

public sealed record ChainTrack(string Name, string? Description, bool IsFallback, ChainRecorder Steps);

public readonly record struct ChainStep(ChainStepKind Kind, Type? Junction, Type? In, Type? Out)
{
    public string? Name { get; init; }
}

public enum ChainStepKind
{
    Chain = 0,
    IChain = 1,
    ShortCircuit = 2,
    Extract = 3,
    Resolve = 4,
    Seed = 5,
    Decide = 6,
    Switch = 7,
    Gate = 8,
    Scale = 9,
    Parallel = 10,
    Checkpoint = 11,
}

public static class ChainVerification
{
    public static IReadOnlyList<ChainFault> Verify(
        ChainRecorder chain,
        Type input,
        Type output,
        Func<Type, bool>? availableElsewhere = null
    );

    public static IReadOnlyList<ChainFault> Verify(
        ChainRecorder chain,
        Type input,
        Type output,
        IServiceProviderIsService container
    );
}

public readonly record struct ChainFault(int StepIndex, ChainStepKind Kind, Type? Junction, string Reason)
{
    public bool IsRefusal { get; init; }
}
```

## Parameters

| Parameter | Description |
|-----------|-------------|
| `chain`| The recording from `DeclaredChain()` |
| `input` | The train's input type, which seeds Memory |
| `output` | The train's return type, which the chain must end holding |
| `availableElsewhere` | Whether a type the chain never produces can still be supplied by the container. Without it, every junction taking an injected service reads as a fault |
| `container` | The container the train runs with. Answers what `availableElsewhere` would, and also turns on the constructor check below |

## Members

### ChainRecorder

| Member | Description |
|--------|-------------|
| `Steps` | The declared steps, in order. A step naming a type that is not a junction is kept with no `In` or `Out`, so a step's index is always its written position |
| `TracksAt(stepIndex)` | The tracks a `Switch`, `Gate` or `Scale` step declares, or the branches of a `Parallel`, each with its own recording (`ChainTrack.Steps`); empty for any other step |
| `Refusals` | Things the declaration did that no step can express, each phrased for whoever has to fix it: awaiting before returning, returning a result instead of ending in `Resolve()`, ending in `Resolve(value)`, `IChain` or `AddServices` of a class, `AddServices` of null, `Chain` or `ShortCircuit` of a type that is not a junction, `Chain<T>()` or `ShortCircuit<T>()` of a junction Trax cannot build (not exactly one public constructor, abstract, or an interface), among them. The routing steps, [`Parallel`](/docs/sdk-reference/train-methods/parallel#what-the-startup-check-refuses) and [`Checkpoint`](/docs/sdk-reference/train-methods/checkpoint) add their own, and two junctions or checkpoint states with the same short name are refused too ([Node ids](/docs/sdk-reference/train-methods/chain-graph#node-ids)) |

`ChainTrack` is one track of a routing step or one branch of a `Parallel`: its `Name`, the `Description` offered to the decider, whether it `IsFallback` (`Otherwise` or `Unsure`), and its own recording in `Steps`.

### ChainStep and ChainStepKind

| Field | Description |
|-------|-------------|
| `Kind` | Which chain primitive declared the step |
| `Junction` | The junction type, or null for a step that names none |
| `In` | The type the step consumes from Memory, or null |
| `Out` | The type the step contributes to Memory, or null |
| `Name` | The name of an inline step, or of a class chained by its own `Run`; null for every other step. A step that reads several values has a tuple of their types as `In`, but each is read from Memory or the container on its own (see [Chain](/docs/sdk-reference/train-methods/chain#inline-steps)) |

| `ChainStepKind` | Declared by |
|-----------------|-------------|
| `Chain` | `Chain<TJunction>()` and its overloads, and `Chain(name, step)` |
| `IChain` | `IChain<TJunction>()` |
| `ShortCircuit` | `ShortCircuit<TJunction>()` |
| `Extract` | `Extract<TIn, TOut>()`, projecting a value already in Memory |
| `Resolve` | `Resolve()` |
| `Seed` | A value handed to the chain directly, by `AddServices(value)` or `Extract<TIn, TOut>(value)`, which puts its type into Memory without a junction producing it |
| `Decide` | One question of a [Decide](/docs/sdk-reference/train-methods/decide), or the question an asking `Switch`, `Gate` or `Scale` puts first. Its `Junction` is the decider, `In` the state and `Out` the decision |
| `Switch`, `Gate`, `Scale` | The routing step itself. `In` is the decision it routes on and `Out` the `TrackTaken<T>` it records; its tracks are in `TracksAt` |
| `Parallel` | A [Parallel](/docs/sdk-reference/train-methods/parallel) step; its branches are in `TracksAt` |
| `Checkpoint` | A [Checkpoint](/docs/sdk-reference/train-methods/checkpoint); `In` is its state |

### ChainFault

| `ChainFault` member | Description |
|---------------------|-------------|
| `StepIndex` | The step's position, counting from zero. A refusal about the whole chain rather than one step sits one past the last step |
| `Kind` | The step's kind. `Resolve` for a refusal about the whole chain |
| `Junction` | The junction the step names, or null |
| `Reason` | What is wrong, phrased for whoever has to fix it |
| `IsRefusal` | True for one of `Refusals`, false for a fault the replay found. A refused step records no output, so faults after it may be its consequences |

## Returns

`DeclaredChain()` returns the recording. `Verify` returns every fault it finds, empty when the chain lines up.

## Behavior

`DeclaredChain()` runs `Junctions()` against a monad that records each chain call's type arguments instead of executing it, and returns the recording. Nothing is resolved from the container and no junction runs, including on a monad created through `NewMonad()` while declaring. `NewMonad()` is the seam `ServiceTrain` uses to supply its container, not an extension point: it is `protected` because the published Trax.Effect overrides it, and hidden from completion.

`IsDeclaringChain` is true while the chain is being read. Per-execution accessors check it: `ServiceTrain.TrainInput` and `TrainOutput` throw `ChainDeclarationException` while it is true.

**Throws**: `ChainDeclarationException` when the train reads per-execution state while declaring, and whatever else `Junctions()` itself throws while it is read (a train that never overrides it throws `NotImplementedException`, for instance). A declaration that completes but is wrong, such as a body that awaits, returns a result, or starts a second chain in a separate statement, is recorded as a refusal instead.

`Verify` replays the recording over the types Memory would hold and returns every step that does not line up, plus one fault per refusal. The rules it applies are in [Trains & Junctions](/docs/core/trains-and-junctions#what-the-check-counts-as-available).

Given the `container`, it also checks every junction Trax builds from its constructor (`Chain<T>()` and `ShortCircuit<T>()`): each constructor argument has to be in Memory by that step, registered in the container, the container itself, or an `ILogger<T>` an `ILoggerFactory` in Memory can make. A tuple argument is assembled from Memory only. A junction passed as an instance, or resolved by `IChain`, is already built and is not checked. The overload without a container leaves constructors unchecked. The host's startup check passes the container, from Trax.Mediator 1.23.3, so a junction whose constructor argument nothing supplies stops the host rather than failing its first run.

| Type | Namespace | When |
|------|-----------|------|
| `ChainDeclarationException` | `Trax.Core.Exceptions` | A train read `TrainInput` or `TrainOutput` while its chain was being declared. The message names the train and the member |
| `ChainRecordedException` | `Trax.Core.Exceptions` | The sentinel `Resolve()` returns as `Left` while a chain is being read. The reader discards it; it should never be observed outside chain reading. It is public only because it shipped public, and is hidden from completion: do not catch, match on or throw it |

## Example

```csharp compile
using Trax.Core.Monad;

var train = new OrderTrain();
var chain = train.DeclaredChain();

foreach (var fault in ChainVerification.Verify(chain, typeof(OrderInput), typeof(OrderResult)))
    Console.WriteLine($"step {fault.StepIndex} ({fault.Kind}): {fault.Reason}");
```

## See also

- [ChainGraph](/docs/sdk-reference/train-methods/chain-graph)
- [The host checks every chain before it serves traffic](/docs/core/trains-and-junctions#the-host-checks-every-chain-before-it-serves-traffic)
- [Junctions](/docs/sdk-reference/train-methods/junctions), what a declaration may contain
