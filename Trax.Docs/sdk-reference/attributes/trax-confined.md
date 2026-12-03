---
title: TraxConfined
description: Reference for TraxConfinedAttribute, the base of an attribute that lets a train run only in processes that registered a given service.
type: reference
area: trains
package: Trax.Effect
namespace: Trax.Effect.Attributes
source:
  - Trax.Effect/src/Trax.Effect/Attributes/TraxConfinedAttribute.cs
parent: Attributes
grand_parent: SDK Reference
nav_order: 8
---

# TraxConfined

The base of an attribute that confines a train to the processes that registered a given service.
In any other process the train refuses to run. [TraxSandbox](/docs/sdk-reference/attributes/trax-sandbox)
is one: its train runs only inside a sandbox.

## Signature

```csharp fragment
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public abstract class TraxConfinedAttribute : Attribute
{
    public abstract Type Host { get; }
    public abstract string Refusal(Type train);
}
```

## Members

| Member | Description |
|--------|-------------|
| `Host` | The service only the processes the train may run in register. |
| `Refusal(Type train)` | The message the refusal carries, for a train of that class. |

## Behavior

- The check is in `ServiceTrain`, so it holds on every path that reaches the train: the train
  bus, `ITrainExecutionService`, the scheduler's workers, a run or queue from the GraphQL API or
  the console, and the train injected and run directly with `Run` or `RunEither`.
- Outside its host the train throws a `TrainException` carrying `Refusal` before any of its own
  code: no junction, no `OnStarted`, no `QueueSubjectKey` or `OnQueue`. A run is recorded as
  failed with that message.
- It fails closed. A process without the `Host` service refuses, and so does a train with no
  container.
- A class derived from a confined train is confined too, whatever the derived attribute's
  `Inherited` says.
- Reading the train's declared chain, as the startup check does, is not a run and is not refused.

## See also

- [TraxSandbox](/docs/sdk-reference/attributes/trax-sandbox)
