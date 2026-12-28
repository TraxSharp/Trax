---
title: RecordRuns
description: Reference for RecordRuns, one call that turns on every effect recording what a run did, with junction data off unless asked for.
type: reference
area: effects
parent: Configuration
grand_parent: SDK Reference
nav_order: 23
package: Trax.Effect.JunctionProvider.Progress
namespace: Trax.Effect.JunctionProvider.Progress.Extensions
source:
  - Trax.Effect/src/Trax.Effect.JunctionProvider.Progress/Extensions/RecordRunsExtensions.cs
---

# RecordRuns

Turns on, in one call, the effects that record what each run did.

## Signatures

```csharp fragment
public static TraxEffectBuilderWithData RecordRuns(
    this TraxEffectBuilderWithData builder,
    bool junctionData = false
);
```

## Parameters

| Parameter | Description |
|---|---|
| `junctionData` | Whether the junction log carries each junction's serialized output. Off unless asked for: a junction's output can hold what the run's input and output do not. |

## Behavior

The same as calling these, in this order, with their defaults:

1. [SaveTrainParameters](/docs/sdk-reference/configuration/save-train-parameters), each run's input and output.
2. [AddJunctionLogger](/docs/sdk-reference/configuration/add-junction-logger)`(serializeJunctionData: junctionData)`, a
   log entry around each junction.
3. [AddJunctionProgress](/docs/sdk-reference/configuration/add-junction-progress), the junction a run is on, and a
   requested cancel honoured between junctions.
4. [AddDecisionRecording](/docs/sdk-reference/configuration/add-decision-recording), the answer to every question a
   run asks.
5. [AddJunctionEvents](/docs/sdk-reference/configuration/add-junction-events), each step published and stored.

It comes after a data provider. Call it instead of the five, not beside them.

## Example

```csharp compile
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;

services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UsePostgres(connectionString).RecordRuns())
);
```
