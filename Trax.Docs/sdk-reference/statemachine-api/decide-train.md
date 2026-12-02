---
title: IDecideTrain
description: Reference for IDecideTrain, the library train a state runs when it makes a decision a lexicon declares, and the decider a host registers for it.
type: reference
area: machines
parent: State Machine API
grand_parent: SDK Reference
nav_order: 21
package: Trax.StateMachine.Persistence
namespace: Trax.StateMachine.Persistence.Decisions
source:
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/IDecideTrain.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionAsking.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionAbout.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionChosen.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecideTrain.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionRetries.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecidersStartupValidator.cs
---

# IDecideTrain

The one train every decision a lexicon declares runs as. A state that `Decides:` a decision names
`Trax.StateMachine.Persistence.Decisions.IDecideTrain` in `host.json`, with the decision beside it, and the host runs
this train when the state is entered. A host never implements or calls it; it registers the decider that answers it.

## Signature

```csharp fragment
namespace Trax.StateMachine.Persistence.Decisions;

public interface IDecideTrain : IServiceTrain<DecisionAsking, DecisionChosen>;

public sealed record DecisionAsking(string Machine, string State, string Decision, string? About);

public sealed record DecisionAbout(string About);

public sealed record DecisionChosen(string? Choice, double Confidence);
```

## Types

| Type | What it is |
|------|------------|
| `DecisionAsking` | The train's input, built by the server when the state is entered: the machine, the state, the decision's name and the value of the decision's `About:` field. A string is carried as its text, anything else as its JSON. Nothing else of the context is carried, and no client writes it. |
| `DecisionAbout` | What the decider is handed as `DecisionRequest.State`: the judged value alone. It serializes as `{ "about": "..." }`. |
| `DecisionChosen` | The train's output, which the state's outcomes route on: `Choice`, the answer taken (an option, `Yes` or `No`, or a level), null when the decider was unsure; and `Confidence`, from 0 to 1. |

## Registering the decider

A decision is answered by the `IDecider` registered under its `Decided by:` key, `default` when it names none. Register
one per key on every host that serves the machines:

```csharp fragment
services.AddKeyedSingleton<IDecider>("default", new ScriptedDecider()
    .Answer("ticket-route", _ => new ChoiceAnswer("Refund", 0.8)));
```

The question's key is the decision's name, so a `ScriptedDecider` in a test answers it with `Answer(name, ...)`. A host
that serves a decision whose key has no decider registered refuses to start, naming the key and the decisions it
answers.

## Behavior

- **Registered only where it is used.** `AddStateMachines` registers the train, and the check of its deciders, only
  when the host file `ServeFeatures` loads declares a decision. A host whose machines decide nothing is unchanged, and a
  worker that does not serve the machines never runs it: its dispatcher leaves the run for a host that does.
- **An ordinary invoked run.** It is queued in the transaction that enters the state, counted against the owner's
  live-run cap, and its outcome comes back to the state as any invoked train's does. Each answer is recorded on the run
  by `AddDecisionRecording`, so `operations.decisions` shows it.
- **Unsure is an answer.** An answer under its option's bar, or the decision's `At least:`, is a done outcome with no
  choice, which the state's `when unsure` outcome takes. A decision that `Refuses to guess` fails the run instead.
- **Outages are asked again.** A decider that throws (an outage, a throttle, a timeout) fails the run, and the run is
  queued again through the work queue, 5 seconds later and doubling, up to five runs in all. The state keeps waiting
  meanwhile. When the fifth fails, the state takes its failed outcome.
- **Wrong answers are not.** An answer that names no option, a confidence outside 0 to 1, a decision the host file does
  not declare for that state, and a judged field with no value fail the run once, and the state takes its failed
  outcome.

## See also

- [Decisions](/docs/core/decisions)
- [Feature machines](/docs/sdk-reference/statemachine-api/feature-machines)
- [InvokedRun](/docs/sdk-reference/statemachine-api/invoked-run)
