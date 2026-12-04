---
title: IDecideTrain
description: Reference for IDecideTrain, the train a state runs to make a decision a lexicon or a C# Decides declares, and the decider a host registers.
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
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionTrain.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionRetries.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecidersStartupValidator.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionBudget.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/DecisionBudgetOptions.cs
---

# IDecideTrain

The one train every decision a lexicon declares runs as. A state that `Decides:` a decision names
`Trax.StateMachine.Persistence.Decisions.IDecideTrain` in `host.json`, with the decision beside it, and the host runs
this train when the state is entered. A host never implements or calls it; it registers the decider that answers it.

A C# machine declares the same with [`Decides<TDecision>`](/docs/sdk-reference/statemachine-api/machine#idecidesbuilder):
its state runs this train, with the decision read from the enum's `[Asks]` and its members' `[Description]`s, under
the same budget, retries and record. `DecidesYesNo<TQuestion>` and `DecidesScore<TLevel>` declare a yes or no decision
and a score the same way, with per-answer bars and costly answers as a lexicon's `Option:` lines have them.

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
  when the host file `ServeFeatures` loads declares a decision, or a C# machine it registers declares `Decides`. A host whose machines decide nothing is unchanged, and a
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

## Budget

A decision is a paid call to a model that finishes in a second, so the live-run cap bounds how many run at once but not
how many are asked. A customer who starts and sends tickets in a loop could buy as many as they can send. Every host
that serves a decision holds each owner to a budget per window, configured on `AddStateMachines`:

```csharp fragment
services.AddTrax(trax => trax
    .AddEffects(effects => effects.UsePostgres(connectionString))
    .AddStateMachines(o => o
        .ServeFeatures("machines/")
        .DecisionBudget(b =>
        {
            b.PerOwner = 20;
            b.Window = TimeSpan.FromMinutes(1);
            b.Decision("ticket-route", perOwner: 5);
            b.RefusalMessage = "You have sent a lot of tickets. Try again in a minute.";
        }))
    .AddMediator(typeof(Program).Assembly)
);
```

| `DecisionBudgetOptions` | Default | What it is |
|------|---------|------------|
| `PerOwner` | 60 | The decisions one user may set off in a window, across every machine they own. Zero refuses every one. |
| `SystemOwned` | 600 | The decisions every system-owned instance together may set off in a window, host-wide. |
| `Window` | one minute | How far back decisions are counted, a sliding window ending at the write. More than zero and at most an hour. |
| `RefusalMessage` | "Too many requests like this one in a short time. Wait a little, then try again." | What a refused client is told, as written. |
| `Decision(name, perOwner, systemOwned)` | none | A budget of its own for one decision. It is asked only while the owner's count of every decision is below it, so a lower one keeps a costly decision rarer and a higher one lets a cheap one go on after the rest are refused. `systemOwned` keeps `SystemOwned` when left out. |

The defaults are also the constants `DefaultPerOwner`, `DefaultSystemOwned`, `DefaultWindow` and
`DefaultRefusalMessage`, and `MaxWindow` is the longest window. A host that never calls `DecisionBudget` has these
defaults; there is no setting for no budget. When `AddStateMachines` runs, a negative
`PerOwner`, `SystemOwned` or `Decision(...)` budget, or a `Window` out of range, throws `ArgumentOutOfRangeException`;
an empty `RefusalMessage` or decision name, or a `Decision(...)` naming a decision the host file does not declare, throws
`ArgumentException`; and a decision given a budget twice throws `InvalidOperationException`. Calling `DecisionBudget`
without `ServeFeatures` is refused, unless a C# machine declares `Decides`. A decision is named in the budget by its
lexicon name or, for a C# decision, its question key.

How it is held:

- **Refused at the send.** The budget is checked when a write would enter a deciding state, the way a guard is: past
  it, the send is refused with `INVOKE_LIMIT_REACHED` and the message, the instance stays where it was, and no run is
  queued and no decider is called. A start into a deciding state is refused the same way.
- **Counted with the move.** The count is of the runs of this train the owner queued in the window, read in the
  transaction that enters the state, under a lock on the owner on Postgres (SQLite serializes writes already). Sends
  that race, on one host or many, are counted one after another, so they never pass the budget together.
- **What counts.** Every run queued counts, whichever decision and machine it was, including one cancelled before it
  ran. A decider's retry after an outage runs under the same entry and is not counted again. A user is counted by their
  own runs, which the count still finds after their instance is gone.
- **System-owned instances share one budget.** A policy, a timer or an outcome that would enter a deciding state past
  it is not applied: a policy's fire and a timer are logged as a warning and dropped, not tried again, and an outcome
  takes the state's failed outcome as any refused run does.
- **Runs are counted while they are kept.** The count reads `trax.work_queue`, so a metadata cleanup whose retention is
  shorter than the window lets runs it deleted stop counting. Keep the retention longer than the window.

The budget bounds what one owner buys; it does not bound how many requests the host sends the model at once. Set
`SystemOneOptions.MaxConcurrentRequests` on [`AddSystemOneDecider`](/docs/sdk-reference/configuration/add-system-one-decider)
on every host that runs decisions, so a burst from many owners waits for a slot instead of being turned away by the
provider with a 429 or 529, which fails the run and spends one of its retries.

## See also

- [Decisions](/docs/core/decisions)
- [Feature machines](/docs/sdk-reference/statemachine-api/feature-machines)
- [InvokedRun](/docs/sdk-reference/statemachine-api/invoked-run)
