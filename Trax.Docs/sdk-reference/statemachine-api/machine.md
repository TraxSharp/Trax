---
title: Machine
description: "Reference for Machine<TState, TTrigger> and its builders: IMachineBuilder, IStateBuilder, IInvokeBuilder, IDecidesBuilder, ITransitionBuilder and IR export."
type: reference
area: machines
parent: State Machine API
grand_parent: SDK Reference
nav_order: 2
package: Trax.StateMachine.Persistence
namespace: Trax.StateMachine.Persistence
source:
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Machine.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/IMachine.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/EffectBinding.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/BuiltMachine.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IIrStateBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IIrMachineBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IIrTransitionBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IMachineBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IStartBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IReadRuleBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ITimerBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IDifferentialBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IStateBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ITransitionBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/MachineBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IInvokeBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IDecidesBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IDecisionTrain.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/MachineBuilder.Decides.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/MachineBuilder.Shorthand.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IInvokeInputBuilder.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/InvokeTakes.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/Rules/BoundarySamples.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/YesNo.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/Decisions/DecisionTrain.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/InvokeOutcomeKind.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/InvokeOutcome.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/OutcomeEdge.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/SpawnDefinition.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/InvokeDefinition.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/OutcomeTriggers.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/MachineTimers.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/TimerDefinition.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/SnapshotTimer.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/TimerTriggers.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IsoDuration.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/IsoDurationJsonConverter.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/MachineTrigger.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/TriggerKind.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/MachineState.cs
redirect_from:
  - /docs/sdk-reference/statemachine-api/fluent-authoring
---

# Machine

A machine is a subclass of `Machine<TState, TTrigger>` that declares itself in `Configure`. `TState` and `TTrigger`
are the host's own enums. The builder compiles to the same total engine (`SnapshotMachine<TState, TTrigger>`) the
conformance fixtures drive. `Machine<TState, TTrigger>` ships in `Trax.StateMachine.Persistence`; the builder
interfaces ship in `Trax.StateMachine`.

## Signature

```csharp fragment
namespace Trax.StateMachine.Persistence;

public abstract class Machine<TState, TTrigger> : IMachine
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    protected abstract void Configure(IMachineBuilder<TState, TTrigger> machine);
}
```

## Members

`IMachine` is the machine-agnostic handle a host discovers and the registry keys on. `Machine<TState, TTrigger>`
implements it.

| Member | Type | Description |
|--------|------|-------------|
| `Name` | `string` | The machine's id, from `Id(...)`. |
| `HasEffect` | `bool` | Whether the machine binds an effect with `RunsOnce`. |
| `SchemaHash` | `string?` | Lowercase-hex SHA-256 of `ExportIr()`; null for a machine whose IR export is refused. See [Runtime integrity](/docs/sdk-reference/statemachine-api/runtime-integrity). |
| `Triggers` | `IReadOnlyList<MachineTrigger>` | Every trigger, with its `TriggerKind` and input record. See [Triggers and states](#triggers-and-states). |
| `States` | `IReadOnlyList<MachineState>` | Every state, with its context record. |
| `StartInputType` | `Type?` | The record `Start<TStartInput>` declares, or null. |
| `Corpus` | `string?` | The machine's committed differential corpus, or null. By default it is read once from the embedded resource `machines/{id}/differential.json` in the machine's assembly; virtual, to load it from somewhere else. |
| `SelfCheck()` | `IReadOnlyList<string>` | Replays `Corpus` through the machine's engine; one diff per case it does not reproduce. A machine that declares a differential and has no corpus reports that instead of passing. |
| `ExportIr()` | `string` | The machine's [IR](/docs/sdk-reference/statemachine-api/ir-format) as canonical single-line JSON. See [Exporting the IR](#exporting-the-ir). |
| `CreateService(ISnapshotStore store, IEffectClaimStore? claims, TimeSpan? draftTtl = null)` | `ISnapshotDraftService` | Builds a draft service over a store. A service built here cannot start an instance and applies no per-user cap; the one `ISnapshotMachineRegistry.Service` returns can. `draftTtl` is not read: the draft sweep expires drafts. |
| `CreateEffectRunner(ISnapshotDraftService service, IdempotentEffect idempotent, IServiceProvider services)` | `ISnapshotEffectRunner?` | Builds the effect runner, resolving the effect from `services`; null for a machine with no effect. Hidden from IntelliSense; the registry calls it. |

`Triggers`, `States` and `StartInputType` have default implementations on `IMachine` that throw
`NotSupportedException`; derive from `Machine<TState, TTrigger>` to get them.

## IMachineBuilder

| Method | Description |
|--------|-------------|
| `Id(string id)` | The machine's stable name (what the `machine` mutation field selects). It must be kebab-case, matching `^[a-z][a-z0-9]*(-[a-z0-9]+)*\z` (`checkout`, `turnstile-two`; a trailing newline is refused too), because it becomes a file name, a module name and a key segment in everything generated from the machine. Anything else throws `ArgumentException`. |
| `Version(int version)` | The definition version stamped onto every snapshot. |
| `StartsAt(TState state, Func<JsonObject> context)` | The initial state and a factory for its context. A factory, not a value, so instances never alias. |
| `MigrateFrom(int fromVersion, Func<string, JsonObject, MigrationResult> migrate)` | Forward-migrate a stored snapshot from `fromVersion` to this definition's version. The migrator gets the stored state name and context and returns a `MigrationResult`. |
| `Differential(Action<IDifferentialBuilder> configure)` | Authors the cross-language differential fuzzing inputs (test-only): per-trigger input samples, per-state seed contexts, and dense probe contexts. Exported into the IR's `differential` block so the differential harness enumerates off the one C# source, with no hand-written machine.json. Only valid on a declaratively-authored machine. See [IDifferentialBuilder](#idifferentialbuilder). |
| `In(TState state)` | Opens a state to declare its context rule and outgoing transitions. Returns an `IStateBuilder`. |
| `Context<TContext>()` | The context of every state that declares none: when the machine is built, each state without its own `Context` or `Holds` takes `TContext`, as if it had called `In(state).Context<TContext>()`. A state that declares one keeps it, and `Context()` on a state declares an empty one. The IR is the same as writing it on every state. |
| `LookupFrom<TContext>(string name, params Expression<Func<TContext, object?>>[] from)` | Binds the lookup `name` to the delegate the host registers under that name with `StateMachineOptions.Lookup`, given these context fields in order. `Build` throws for a move that reads it from a state whose context lacks one of them. A lexicon's `Lookup: name from field`. See [Rules](/docs/sdk-reference/statemachine-api/rules#behavior). |
| `SystemOwned()` | The machine's instances belong to the system: only [`IMachineInstances.Start`](/docs/sdk-reference/statemachine-api/machine-instances) creates one, and no user's draft operation reaches the machine (they answer `UNKNOWN_MACHINE`). A train it invokes is authorized in the trusted execution scope, so the host refuses one that declares `[TraxAuthorize]`. Without it a machine is user-owned and `Start` refuses it. See [Invoking a train](/docs/statemachine/invoking-trains#who-a-run-belongs-to). |
| `InvokedRunLimit(int limit)` | The most live invoked runs one user may already hold, counted across every machine, for entering one of this machine's invoking states to be allowed; past it the entry is refused with `INVOKE_LIMIT_REACHED`. Defaults to 10; at least 1. System owners are not capped. See [Invoking a train](/docs/statemachine/invoking-trains#who-a-run-belongs-to). |
| `CustomGuard(string name, Func<JsonObject, JsonNode?, bool> guard)` | Binds the C# handler for `new Rule.Custom(name)`, wherever the machine uses it (a `When` or a `Requires`, nested or not). The TypeScript twin's `customGuards` is the other half. |
| `CustomReducer(string name, Func<JsonObject, JsonNode?, JsonObject> reducer)` | Binds the C# handler for `new Reduction.Custom(name)`: it gets the context and the trigger input and returns the destination context. The twin's `customReducers` is the other half. |
| `Decides<TDecision>(TState state, Action<IDecidesBuilder<TState, TDecision>> outcomes)` | Makes `state` decide `TDecision`, an enum carrying `[Asks]`: entering it runs the library decide train, [`IDecideTrain`](/docs/sdk-reference/statemachine-api/decide-train), with the decision's key and the value of the one context field it judges, and the answer takes the outcome declared for it. Same train, budget, retries and record as a decision a lexicon declares. See [IDecidesBuilder](#idecidesbuilder). |
| `DecidesYesNo<TQuestion>(TState state, Action<IDecidesBuilder<TState, YesNo>> outcomes)` | Makes `state` decide a yes or no question: `[Asks("...", Yes = "...", No = "...")]` on the marker type `TQuestion` is the question and what each answer means, as for a train's `YesNo<TQuestion>`. The answers are `YesNo.Yes` and `YesNo.No`. A lexicon's `Decision: ... yes or no`. |
| `DecidesScore<TLevel>(TState state, Action<IDecidesBuilder<TState, TLevel>> outcomes)` | Makes `state` score on the levels of `TLevel`, an enum carrying `[Asks]` whose members, lowest value first, are the levels, each with a `[Description]`. The level the score rounds to takes its outcome. A lexicon's `Decision: ... on a scale` with its `Level:` lines. |

`Build()` throws `InvalidOperationException` for a custom rule or reduction whose name has no handler bound,
so an unbound name fails when the machine is built rather than refusing its edge forever. It also throws for a
machine that binds more than one effect with `RunsOnce`: a machine runs exactly one irreversible effect, and a
second binding would otherwise be declared and never run. And it throws for a machine that enters its effect's
target state by any transition other than the effect's own: that state means the effect ran, and a plain advance
of the other edge would put a draft there without it. A self-loop on the target does not enter it and is
allowed. It throws, too, for a machine that sends the effect's trigger on any other transition: the server
supplies that trigger's input and the twin and generated clients treat it as effect-bound wherever it is sent, so
it is sent on the effect's edge only. Handlers may be
bound before or after the rules that name them. `CustomGuard` and `CustomReducer` are default interface
methods that throw `NotSupportedException` on a custom `IMachineBuilder` implementation that does not
override them.

## IStateBuilder

| Method | Description |
|--------|-------------|
| `Holds(Func<JsonObject, string?> validator)` | The state's context rule: return `null` when valid, or a reason string. Enforced on rehydrate and on advance. |
| `Context<TContext>()` | The declarative, string-free replacement for `Holds`: the state's context shape comes from a record. Field names, JSON types, nullability, and attribute constraints (`[MinLength(1)]`) become both the validator and the exportable schema. |
| `Context()` | Declares that the state carries no context (an empty schema). |
| `Requires(Rule constraint)` | A per-state policy layered on the schema (composed, ANDed, chainable): what the state demands beyond its shape, e.g. a complete draft or an absent receipt. Exports as the state's `invariants` entry. Build the rule with the [Rules vocabulary](/docs/sdk-reference/statemachine-api/rules). |
| `Committed()` | Marks the state as completed. A soft autosave can neither put a draft into it nor move a draft out of it (except a reset to the initial state); only the effect runner puts a draft there. See [what each path may write](/docs/sdk-reference/statemachine-api/persistence-ports#what-each-path-may-write). |
| `On(TTrigger trigger)` | Starts a transition out of this state. Returns an `ITransitionBuilder`. |
| `Invokes<TTrain>()` | Runs `TTrain` as the next row does, with the input and output types read from the one `IServiceTrain<TInput, TOutput>` it derives (`ArgumentException` otherwise), and its input taken from the context by name: `.Takes((CheckoutContext c) => c.Lines, c => c.PaymentToken)` gives each named context field, through its JSON, to the input field of the same name, so a list of one record fills a list of another with the same fields. Returns an `IInvokeInputBuilder`, whose `Takes` returns the `IInvokeBuilder`. `Build()` refuses a state that never calls `Takes`, a field the state's context does not have, one the input does not have or types differently (a nullable context field into a field that may not be null included), and an input field that may not be null and is not named. |
| `Invokes<TTrain, TInput, TOutput>(Func<JsonObject, TInput> input)` | Runs the train `TTrain` (its interface, an `IServiceTrain<TInput, TOutput>`) whenever the machine enters this state; `input` builds the run's input from the context, on the server only. Returns an [`IInvokeBuilder`](#iinvokebuilder). A state invokes at most one train. See [Invoking a train](/docs/statemachine/invoking-trains). |
| `Spawns<TChild, TContext, TOutput>(Expression<Func<TContext, Guid?>> childId, Func<JsonObject, JsonObject>? context = null)` | Starts a child machine `TChild` whenever the machine enters this state, owned as this instance is, in the child's initial state with the context `context` builds (null: the child's own). The server writes the child's id into the `childId` field of this state's context. Returns an [`IInvokeBuilder`](#iinvokebuilder): the child's end is the outcome, with the fields of its context `TOutput` names as the `OnDone` input. A state invokes or spawns at most one thing. See [Spawn a child machine from a state](/docs/statemachine/spawning-child-machines). |
| `Ends()` | Marks the state as where the machine ends when a parent spawned it: entering it gives the parent `OnDone`. A state ends or fails, not both, and invokes or spawns nothing. |
| `Fails()` | Marks the state as where the machine fails when a parent spawned it: entering it gives the parent `OnFailed`. |

## IInvokeBuilder

Says where an invoked train's outcome, or a spawned child's end, goes. It is also the state's
`IStateBuilder`, so the state's transitions follow it. Every target joins the machine's reserved states.

| Method | Description |
|--------|-------------|
| `OnDone(TState target, Rule? when = null, Reduction? reduce = null)` | Where a successful run goes. Declare one or more; they are tried in declaration order and the first whose `when` holds for the output is taken (null: every output). `when` reads the output as the outcome's input (`Input((MyOutput o) => o.Field)`); `reduce` builds the target's context from it (null keeps the context). An output no edge accepts is a `NO_TRANSITION` to the engine; on the server the finished run is applied as `OnFailed` with the reason `invoke-output-unaccepted`. |
| `OnFailed(TState target, Reduction? reduce = null)` | Where a failed run goes, a reaped run included. Exactly once. The outcome carries no input. |
| `OnCancelled(TState target, Reduction? reduce = null)` | Where a cancelled run goes. Required, exactly once. The outcome carries no input. |

`Build()` throws `InvalidOperationException`, naming the state, when an invoking state lacks `OnDone`, `OnFailed`
or `OnCancelled`, declares either of the last two twice, invokes or spawns a second thing, names the train by a class
rather than its interface, or names a tuple as the output (its elements are fields, which no guard or reduction can
read), or writes a spawned child's id into a field its declared context does not hold as a `Guid?`. It also throws
when a state is declared with both `Ends()` and `Fails()`, or ends and also invokes or spawns, when an outcome goes to the target of the `RunsOnce` effect, or to the state the machine
`StartsAt` (which would be reserved, so no draft could ever be created) unless that state invokes a train itself, when
an ordinary transition enters a state an outcome goes to (a self-loop is allowed, and so is an edge into an outcome
target that itself invokes a train), or when the `RunsOnce` effect runs from or lands in an invoking state (`An effect
neither runs from nor lands in a state that invokes a train; put a plain state between them.`). An invoked train does
not count against the one `RunsOnce` effect.

`Build()` does not see the host, so it accepts a user-owned machine whose `OnDone`, `OnFailed` or `OnCancelled` (or
timer) enters another invoking state. The host refuses it at startup, naming the machine, the outcome and both
states (`The machine '…' is user-owned, and the OnDone outcome of A enters B, which invokes a train of its own.`); see
[Who a run belongs to](/docs/statemachine/invoking-trains#who-a-run-belongs-to).

## IDecidesBuilder

Declares what a state that decides judges and where each answer goes, for `Decides<TDecision>`, `DecidesYesNo<TQuestion>`
and `DecidesScore<TLevel>`. A choice is an enum: `[Asks("...")]` on it is the question, its question key
(`[Asks(Key = "...")]`, or else the enum's name) is the decision's name, and each member is an answer with a
`[Description]` the decider judges by. A score is the same, its members the levels, lowest value first. A yes or no
decision takes the `[Asks]` on a marker type, with `Yes` and `No` saying what each answer means, and its answers are
`YesNo.Yes` and `YesNo.No`. Each is the decision a lexicon's `Decision:` of that kind declares, and runs the same.

| Method | Description |
|--------|-------------|
| `About<TContext, TField>(Expression<Func<TContext, TField>> field)` | The one top-level context field the decision judges. The decider is given its value alone, a string as its text and anything else as its JSON. Required. |
| `On(TDecision answer, TState target, Rule? when = null, Reduction? reduce = null)` | Where the answer `answer` goes, when `when` also holds. Every member of `TDecision` needs one. Outcomes are tried in the order declared and the first that holds is taken, so several for one answer route it on the context, the last with no `when` as the fallback. `when` reads the context only (`Rules.Field(...)`, or a custom rule), as a lexicon's `Outcome: "..." when Refund and context total is at most 200` does. `reduce` reads the train's output (`choice`, `confidence`) as the outcome's input. |
| `On(IReadOnlyList<TDecision> answers, TState target, Reduction? reduce = null)` | One outcome for several answers, a lexicon's `Outcome: "..." when Low or Normal`: any of `answers` goes to `target`. Write them as a collection, `On([WidgetSize.Few, WidgetSize.Some], ...)`. It has no `when`, as the lexicon's has no rule: to route an answer on the context, give it an `On` of its own. At least one answer, each once. As the first `On` taking a costly answer it is refused (it reads no context); as a later one it is that answer's fallback. |
| `Unsure(TState target, Reduction? reduce = null)` | Where an answer below the bar goes. Required once, unless the decision `RefusesToGuess()`, which refuses it. |
| `Failed(TState target, Reduction? reduce = null)` | Where a failed decision goes: a decider that keeps throwing after its retries, an answer that is not an option, or an unsure answer to a decision that refuses to guess. Required once. |
| `Cancelled(TState target, Reduction? reduce = null)` | Where a cancelled asking goes. Required once. |
| `DecidedBy(string key)` | The key of the `IDecider` that answers, registered with `AddKeyedSingleton<IDecider, T>(key)`. Defaults to `default`. |
| `AtLeast(double confidence)` | The confidence, from 0 to 1, below which an answer is unsure. Defaults to 0. |
| `AtLeast(TDecision answer, double confidence)` | The confidence, from 0 to 1, below which `answer` is unsure, in place of the decision's bar: a lexicon's `Option: Refund "..." at 0.7`. |
| `Costly(TDecision answer)` | Marks `answer` costly, a lexicon's `costly`: the first `On` that takes it has a `when` reading a context field other than the judged one (or a custom rule), and a later `On` takes it where that rule fails, with no `when` or the opposite one (`AtMost(200)` and `GreaterThan(200)`). A confident answer alone never reaches the costly state. |
| `EvalAtLeast(double accuracy)` | The floor, from 0 to 1, on the decision's recorded accuracy: a lexicon's `Eval: at least 0.9`. It changes nothing the running machine takes. It is part of the decision the host serves (a lexicon declaring the same decision states the same floor), where `trax machine eval --check` and `trax machine from-gherkin --check` hold the decision's recorded answers to it. None by default; given once, as a lexicon's `Eval:` line is. |
| `RefusesToGuess()` | An answer below the bar fails the decision instead of taking `Unsure`. |

`Decides` compiles to the same invoke a state that decides in a lexicon is replayed into: an `Invokes` of
`IDecideTrain` whose `OnDone` edges are guarded on the output's `choice` (one of the answer or answers, and the outcome's `when`
if it has one, or absent for unsure), plus `OnFailed` and `OnCancelled`. The state invokes nothing else, and every target joins the reserved states as any
outcome's does. It throws `ArgumentException`, naming the state, for an enum with no `[Asks]` or a blank one, a member with no
`[Description]` (a choice's or a level; a yes or no answer may go undescribed), a member whose name is not 1 to 100 ASCII
letters, digits, `_`, `-` or `.` (the name is the option the decider is offered), an answer with no `On`, a missing judged
field, a missing or repeated `Unsure`, `Failed` or `Cancelled`, a second `EvalAtLeast`, an `On([...])` with no answer or one answer twice, a `when`
that reads the train's output, or a costly answer taken on the decider's word alone; `AtLeast` and `EvalAtLeast` throw
`ArgumentOutOfRangeException` for a value outside 0 to 1; and `NotSupportedException` on a bare `MachineBuilder`, since the train lives in
`Trax.StateMachine.Persistence`: declare it in the `Configure` of a `Machine<TState, TTrigger>`. When the machine is built,
a state that declares its context (`Context<TContext>()`) is held to it as a lexicon's state is: the field `About` names,
and every context field an outcome's `when` reads, must be a field of that context, or `Build` throws
`InvalidOperationException` naming the decision and the field. A decision the host then cannot ask as a question is
refused when the machines are registered, naming the C# machine and the state that declares it.

```csharp fragment
[Asks("Should this widget request be kept?", Key = "widget-keep")]
public enum WidgetVerdict
{
    [Description("The request names a widget Acme sells and says what it is for.")] Keep,
    [Description("The request is empty, a duplicate, or not about a widget.")] Drop,
}

m.Decides<WidgetVerdict>(WidgetReviewState.Reviewing, d => d
    .About((WidgetReviewContext c) => c.Note)
    .On(WidgetVerdict.Keep, WidgetReviewState.Kept)
    .On(WidgetVerdict.Drop, WidgetReviewState.Dropped)
    .Unsure(WidgetReviewState.Unsure)
    .Failed(WidgetReviewState.Stuck)
    .Cancelled(WidgetReviewState.CalledOff));
```

A yes or no decision with a bar on yes, a score with one outcome for two levels and a floor on its recorded accuracy, and
a costly choice taken only where the context agrees:

```csharp fragment
[Asks("Does this widget request need an answer today?", Key = "widget-rush",
    Yes = "The note names a deadline today.", No = "The note can wait.")]
public sealed record WidgetRush;

m.DecidesYesNo<WidgetRush>(WidgetRushState.Rushing, d => d
    .About((WidgetRushContext c) => c.Note)
    .On(YesNo.Yes, WidgetRushState.Rushed)
    .On(YesNo.No, WidgetRushState.Waits)
    .AtLeast(YesNo.Yes, 0.8)
    .Unsure(WidgetRushState.Unsure)
    .Failed(WidgetRushState.Stuck)
    .Cancelled(WidgetRushState.CalledOff));

m.DecidesScore<WidgetSize>(WidgetRushState.Sizing, d => d
    .About((WidgetRushContext c) => c.Note)
    .On([WidgetSize.Few, WidgetSize.Some], WidgetRushState.Small)
    .On(WidgetSize.Bulk, WidgetRushState.Bulk)
    .EvalAtLeast(0.9)
    .Unsure(WidgetRushState.Unsure)
    .Failed(WidgetRushState.Stuck)
    .Cancelled(WidgetRushState.CalledOff));

m.Decides<RefundVerdict>(TicketState.Triaging, d => d
    .About((TicketContext c) => c.Message)
    .Costly(RefundVerdict.Refund)
    .On(RefundVerdict.Refund, TicketState.Refunds, when: Rules.Field((TicketContext c) => c.OrderTotal).AtMost(200))
    .On(RefundVerdict.Refund, TicketState.Review, when: Rules.Field((TicketContext c) => c.OrderTotal).GreaterThan(200))
    .On(RefundVerdict.Other, TicketState.Support)
    .Unsure(TicketState.Review)
    .Failed(TicketState.Review)
    .Cancelled(TicketState.Review));
```

A host serves the decision when `AddStateMachines` sees the machine: through its assembly scan, or as an `IMachine` the
host registers before that call, as an instance or by a type with a parameterless constructor. `AddStateMachines`
builds the machine then to read its decisions, because whether any machine decides chooses what the mediator
registers. A machine the host registers after `AddStateMachines`, from a factory, or by a type whose constructor takes
arguments is not read, and the host refuses to start: `The machine '…' decides '…' in …, but AddStateMachines did not
read it`, followed by how to register it.

## IInvokeInputBuilder

Returned by `Invokes<TTrain>()`: says which context fields the train takes.

| Method | Description |
|--------|-------------|
| `Takes<TContext>(params Expression<Func<TContext, object?>>[] fields)` | The train's input is these context fields, each given to the input field of its name. Returns the state's [`IInvokeBuilder`](#iinvokebuilder). A field named twice throws `ArgumentException`; what `Build()` refuses is under `Invokes<TTrain>()` above. |

## ITransitionBuilder

| Method | Description |
|--------|-------------|
| `When(Func<JsonObject, JsonNode?, bool> guard)` | Admits the transition only when the guard passes. The first matching edge wins. |
| `When(Rule guard)` | The declarative, exportable guard: admits the edge only when the `Rule` holds. Build rules with the [Rules vocabulary](/docs/sdk-reference/statemachine-api/rules). |
| `WithInput<TInput>()` | Declares this trigger's input as a record. Both engines check every input sent with the trigger against the record's schema before any guard reads it, as strictly as the CLR type, and refuse a mismatch as `INVALID_INPUT` (see [Trigger input](#trigger-input)). The IR carries the schema. |
| `Because(string message)` | The detail surfaced when the `When` before it rejects the trigger. A `When` after a `Because` adds a check the edge also needs: the edge is taken only when every condition holds, and the refusal carries the message of the first one that failed. Each `When` after the first needs a `Because` of its own, or `To(...)` throws. |
| `Reduce(Func<JsonObject, JsonNode?, JsonObject> reducer)` | Computes the next context. Return a fresh JSON object; never mutate the input. |
| `Reduce(Reduction reduce)` | The declarative, exportable reducer: `Set(...).FromInput(...)`, `Clear()`, `Reset()`, `Keep()`. See the [Rules vocabulary](/docs/sdk-reference/statemachine-api/rules). |
| `RunsOnce<TEffect>(string? keyPrefix = null)` | Binds an `ISnapshotEffect` that runs once per send of this transition (at least once if a runner dies mid-call, always under the same key), keyed on `{keyPrefix}:{user}:{id}`. Omit `keyPrefix` and it defaults to `{machineId}:{trigger}`. On the server only the send fires this transition: an advance of its trigger through the draft service or `IMachineInstances.Advance` is refused as `EFFECT_BOUND`. The engine's own `SnapshotMachine.Advance` and the TypeScript twin's `advance` do not refuse it and fire the edge like any other. A machine binds at most one. |
| `To(TState state)` | The destination state. Also closes the transition, so you can chain another `On(...)`. |

## IDifferentialBuilder

Authors a machine's differential fuzzing inputs, consumed only by the cross-language differential test: the
harness enumerates the reachable space plus these inputs, records each outcome into a committed corpus, and
every runtime replays it. Declared in C# so the machine is the single source; the IR carries them and the
generated runtime machine strips them. The harness always fires a no-input case per trigger, so an explicit
empty sample is a distinct case. Typed overloads serialize the record with camelCase names (nulls kept);
raw `JsonObject` overloads give exact control.

| Method | Description |
|--------|-------------|
| `Sample<TInput>(TTrigger trigger, TInput input)` | A representative input for a trigger, from a typed record. |
| `Sample(TTrigger trigger, JsonObject input)` | The same, as a raw JSON object. |
| `EmptySample(TTrigger trigger)` | An empty (`{}`) input for a trigger, distinct from the always-added no-input case. |
| `Seed<TContext>(TState state, TContext context)` / `Seed(TState state, JsonObject context)` | A seed context used as a BFS start point, reaching states the initial snapshot can't. A state may be seeded more than once, and the search starts from every seed, so each one's successors are in the corpus too. The same context twice for one state is refused at `Build`, naming the state. |
| `Probe<TContext>(TContext context)` / `Probe(JsonObject context)` | A dense probe context crossed with every state, exercising guards and validators on unreachable-but-sendable snapshots. |
| `OutcomeSample<TOutput>(TState invokingState, TOutput output)` | A representative output of the train the state invokes, fired as its `<State>.done` outcome trigger. Every outcome trigger is also fired with no input. `Build` refuses a sample for a state that invokes nothing. |
| `SamplesFromRules()` | Adds the inputs the rules imply, when the machine is built: for every trigger with `WithInput`, one input whose fields hold a plain value of their type (`"a"`, `0`, `false`, `[]`, the first listed value, a valid date or id for a field with a format), then that input with one field moved to each side of each guard and check over the input: `""` for `NonEmpty`, a length or a number just below, at and just above its bound, each value of `IsOneOf`, `true` and `false`, and `null` for `Present`, `Absent` and `AbsentOr()`. A string or list longer than 1024 is not sampled. An input already sampled, by hand or by another rule, is not added twice, and the derived ones follow the hand-written ones. |

## Rules, start, reads and timers

These declarations describe how a machine is served to clients. Each event, the machine's `start` and its reads
declare who may reach them, and the server checks every event and every `start` against its rule (see
[persistence ports](/docs/sdk-reference/statemachine-api/persistence-ports#actors-start-and-discard)). The draft
service's `Start` validates the start input against its record and applies the reduction to the initial context, and
a host refuses to start while the start of a machine a client can reach copies its input into a field an invoked
train's outcome, the effect or an event gated by `Requires` or `RequiresPolicy` writes.

| Method | Description |
|--------|-------------|
| `ITransitionBuilder.Requires(params string[] roles)` | Only an authenticated caller holding one of `roles`, compared exactly and case-sensitively, may fire this event. Chained `Requires` calls each add a set the caller must also meet. |
| `ITransitionBuilder.RequiresPolicy(string policy)` | Only an authenticated caller who satisfies the authorization policy may fire this event. It combines with `Requires`. |
| `ITransitionBuilder.AnyAuthenticated()` | Any authenticated caller may fire this event. |
| `ITransitionBuilder.Anonymous()` | Any caller may fire this event. A host refuses it on a user-owned machine a client can reach. |
| `IMachineBuilder.Start<TStartInput>(Action<IStartBuilder<TStartInput>> configure)` | Declares the machine's `start`: the record a client starts an instance with, never the context type. `IStartBuilder` takes a declarative `Reduce(Reduction)` from the start input to the initial context, and the same four rules as an event (`Requires`, `RequiresPolicy`, `AnyAuthenticated`, `Anonymous`). |
| `IMachineBuilder.Get(Action<IReadRuleBuilder> rule)` | Declares who may read an instance through `get`. |
| `IMachineBuilder.Watch(Action<IReadRuleBuilder> rule)` | Declares who may watch an instance through its push (`<machine>Changed`). `IReadRuleBuilder` offers `OwnerOnly()`, `Requires(...)`, `RequiresPolicy(...)`, `AnyAuthenticated()` and `Anonymous()`. The push carries what `get` answers, so a host refuses to start when `Watch` admits a caller `Get` refuses. |
| `IMachineBuilder.ReadBy(params string[] roles)` | Lets a caller in any of `roles` read every owner's instances: `get`, the push and views answer them whoever owns the instance. Owners keep reading their own under `Get` and `Watch`. A move stays the owner's, except by a trigger under `MovedBy`. Every such read is recorded in `trax.machine_read` (who read whose instance, how and when) by the store's `GetAcross`, and a store that cannot record one serves none. An id two owners share is read by neither. A system-owned machine refuses it. Without it, nobody reads an instance they do not own. |
| `IMachineBuilder.MovedBy(TTrigger trigger, params string[] roles)` | Lets a caller in any of `roles` fire `trigger` on every owner's instances, as staff accept a customer's return. Each role must also be under `ReadBy`, and the trigger's own rule (`Requires`) must still admit the caller. Each such move is recorded in `trax.machine_read` (`via` `move:<trigger>`) by the store's `GetAcross` before it is made, and written under the owner's key, so the owner's push and views see it. Every other trigger moves only the caller's own instance: a reader across owners who fires one on another's is refused `FORBIDDEN` (recorded, `via` `refused:<trigger>`), and anyone else is answered `NOT_FOUND`. A system-owned machine refuses it. |
| `IMachineBuilder.Discard(Action<IReadRuleBuilder> rule)` | Declares who may delete an instance through `discard`, owner-only being the floor as for `get`. Whatever the rule, a row the server put in its state (an effect's record, an invoked train's outcome, an event gated by `Requires` or `RequiresPolicy`, carried on by a timer), an instance in a state that invokes a train, and one with an effect pending on it is not discarded: the answer is `DISCARD_NOT_ALLOWED`. |
| `IStateBuilder.After(TimeSpan delay)` | Declares the state's timer: once the state has been held for `delay`, the server leaves it. Returns an `ITimerBuilder`, whose `GoTo(TState target)` names where it goes and returns the state builder. The timer starts on every entry (a self-transition included) and is cancelled on leaving; its trigger is `<State>.after`. |
| `IStateBuilder.After<TContext>(Expression<Func<TContext, TimeSpan?>> duration, TimeSpan min, TimeSpan max)` | The same, with the duration read from a context field and bounded by `min` and `max`. The field holds an ISO-8601 duration (`"PT5M"`: days, hours, minutes and seconds, in ASCII digits) and is read once, when the state is entered; entering with a field that is missing, not such a duration, or outside the bounds is refused as `INVALID_INPUT`, never an error. The typed GraphQL surface writes and reads a `TimeSpan` as this duration. |

An event has one rule, whichever state it is sent from: `Build` refuses a machine whose edges of one event declare
different rules (or one declares a rule and another none), and one where a gated event (one that names a role or a
policy) enters the start state from another state, since anyone allowed to start an instance can put one there (unless the start
state invokes a train, where the startup comparison below is the gate). `AnyAuthenticated()`
and `Anonymous()` stand alone; combining either with another rule on one edge throws. Outcome and timer triggers
are the server's own and offer no rule. At startup the host compares every event entering an invoking state, and
the start into an invoking initial state, with the invoked train's `[TraxAuthorize]`, and refuses one whose rule
does not prove the train's: an event's role set must sit inside each of the train's role sets, and it must name
each of the train's policies, since a policy cannot be proven to grant a role.

On a machine that declares rules, `Build` refuses an event any caller may send (no rule, `AnyAuthenticated()` or
`Anonymous()`) that copies from its input a field the server writes: an invoked train's outcome, the effect's
receipt, a spawned child's id, or an event gated by `Requires` or `RequiresPolicy`. It applies whether or not the
machine invokes a train, and a custom reducer counts as copying every field. The message names the event, the field
and its writer, and ends `Leave the field out of <event>'s reduction, or give <event> a rule that gates it.`

A state has at most one timer. `Build` refuses two timers on one state, a timer back into its own state, timers that
form a cycle no event breaks, a timer into an effect's target or an invoked train's outcome target, a fixed duration
that is not positive or is above `MachineTimers.MaxDuration` (366 days), bounds whose minimum is not positive or is
above the maximum or whose maximum is above the cap, and a duration field the state's declared context does not have,
does not type as `TimeSpan?`, or marks `[TraxSensitive]` (a deadline is exported and shown). A selector that is not a
single field builds, but the IR export refuses the machine. A timer's target is not reserved, because a timer carries
the context unchanged; the timed state itself is locked against the soft save, and the generic save
refuses a machine with a timer. A host refuses to start a user-owned machine whose timer enters a state that invokes a
train, since nobody is present to authorize the run.

## Trigger input

A trigger's input is validated in the engine, so every path that fires a trigger checks it: the draft service,
the generic advance, and a host's `IMachineInstances.Advance`, which is trusted for rules but never for input.
The TypeScript twin validates against the same exported schema and gives the same verdict
([ADR 0048](https://github.com/TraxSharp/Trax/blob/main/Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md)).

- **A declared record is checked as strictly as its CLR type.** A missing non-nullable field, a field of another
  JSON type, a fraction in an integral field (`2020.0` is an integer, `1.5` is not), a field the record does
  not declare (a PascalCase key is an unknown field, not an alias), and anything other than an object are
  refused. No input reads as `{}`. A nested record, and each element of a list of records, is checked the same
  way. Constraints such as `[MinLength(1)]` are checked against the input, never the context.
- **Names follow System.Text.Json.** A `[JsonPropertyName]` is the field's name, and a `[JsonIgnore]` member is
  not part of the input.
- **A declarative trigger without `WithInput` takes no input**: only none or `{}` is accepted. An effect-bound
  one takes the `receipt` its effect runner hands it. A trigger whose guard or reducer is a delegate reads the
  input in code nothing can describe, so its input is left to that code unless it declares `WithInput`.
- **Some machines refuse to build.** A record that contains itself has no finite schema, so `WithInput<T>()`
  throws naming it. One trigger has one input schema: `Build()` refuses a trigger whose edges declare different
  records, or a record on one edge and none on another. An invoked train's output type needs a schema too,
  since its output is checked against it before an `OnDone` guard reads it.
- **Never an exception.** A duplicate key, a number outside the range of a double (`1e400`), a string with a
  lone surrogate, or a deeply nested object is refused as `INVALID_INPUT`.

## Exporting the IR

`ExportIr()` turns a built machine into its canonical [IR](/docs/sdk-reference/statemachine-api/ir-format), the
same JSON the [`trax machine` CLI](/docs/reference/cli#state-machines-trax-machine) writes to `<machine>.ir.json`;
the CLI calls `ExportIr()`. It throws `InvalidOperationException` for a machine that made no declarative call, and
for one that mixes the styles and still has a delegate guard (`When(Func...)`), delegate reducer (`Reduce(Func...)`)
or `Holds` validator; the message names each edge (source state, trigger, target) and state.

```csharp compile
string ir = new CheckoutMachine().ExportIr();
```

## Behavior

### Triggers and states

`IMachine.Triggers` lists a machine's triggers as `MachineTrigger(Name, Kind, InputType)` records, where `Kind` is
a `TriggerKind`: `Client`, `EffectBound`, `Outcome` or `Timer`. `Machine<TState, TTrigger>` lists every member of
its trigger enum (`EffectBound` when an edge on it binds the machine's effect, else `Client`, with the record its
`WithInput<T>()` declares or null), then each invoking state's `<State>.done`, `.failed` and `.cancelled` as
`Outcome`, the success outcome's input type being the train's output type, then each timed state's `<State>.after`
as `Timer`, with no input. A typed API is built from this list, and offers no operation for an outcome or a timer,
with two more: `IMachine.States` lists every member of the state enum as a `MachineState(Name, ContextType)`, where
`ContextType` is the record the state's `Context<TContext>()` declares (null for `Context()` or none), and
`IMachine.StartInputType` is the record `Start<TStartInput>` declares, or null when the machine declares no start.
The [machines root](/docs/sdk-reference/graphql-api/machines) types each exposed machine's state, context and
operations from the three.

The engine (`SnapshotMachine`) fires a timer trigger through an entry point of its own, which only the server's reconciler calls, kept
apart from `Advance`, which refuses one as `TIMER_BOUND`. It fires only the timer of the state the snapshot is in (any other
is `NO_TRANSITION`) and carries the context to the timer's target. The IR exports timers in a `timers` block of their
own (state, trigger, target, `after` or `field` with `min` and `max` as ISO-8601 durations, and the union of the rules
of everything that enters the state), never in `inputs` or `triggers`; a machine without timers exports no block.

### Delegate vs declarative

`Holds`, `When(Func...)` and `Reduce(Func...)` take delegates; `Context<T>`, `When(Rule)`, `Reduce(Reduction)` and
`WithInput<T>` take data and also record the `DeclarativeModel` the IR is exported from. Both compile to the same
engine delegates. See [Delegates and declarative rules](/docs/statemachine/delegates-and-declarative-rules).

### Results

Every advance and rehydrate returns a typed result, never an exception: see
[Result codes](/docs/sdk-reference/statemachine-api/result-codes).

## Example

The turnstile from the State Machine sample:

```csharp from=Trax.Samples/samples/StateMachine/Trax.Samples.StateMachine/TurnstileMachine.cs
[TraxMachine]
public sealed class TurnstileMachine : Machine<TurnstileState, TurnstileTrigger>
{
    protected override void Configure(IMachineBuilder<TurnstileState, TurnstileTrigger> m)
    {
        m.Id("turnstile")
            .Version(1)
            .StartsAt(TurnstileState.Locked, () => new JsonObject())
            .Start<EmptyStart>(s => s.Reduce(Keep()).AnyAuthenticated())
            .Get(r => r.OwnerOnly())
            .Watch(r => r.OwnerOnly())
            .Discard(r => r.OwnerOnly());

        m.In(TurnstileState.Locked)
            .Context()
            .On(TurnstileTrigger.Coin)
            .AnyAuthenticated()
            .WithInput<CoinInput>()
            .When(Input((CoinInput i) => i.Coin).IsOneOf("quarter", "dollar"))
            .Because("Only a quarter or a dollar is accepted.")
            .Reduce(Set((UnlockedContext u) => u.PaidWith).FromInput((CoinInput i) => i.Coin))
            .To(TurnstileState.Unlocked);

        m.In(TurnstileState.Unlocked)
            .Context<UnlockedContext>()
            .On(TurnstileTrigger.Push)
            .AnyAuthenticated()
            .Reduce(Clear())
            .To(TurnstileState.Locked);
    }
}
```

## See also

- [Authoring a machine](/docs/statemachine/authoring) and [Declarative authoring](/docs/statemachine/declarative-authoring).
- [Delegates and declarative rules](/docs/statemachine/delegates-and-declarative-rules).
- [Rules vocabulary](/docs/sdk-reference/statemachine-api/rules) and the [declarative data model](/docs/sdk-reference/statemachine-api/declarative-data-model).
- [Invoking a train](/docs/statemachine/invoking-trains).
- [AddStateMachines](/docs/sdk-reference/statemachine-api/add-state-machines).
