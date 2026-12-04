---
title: DataQuestion
description: "Reference for DataQuestion, DataOption and DataQuestionKind, a question whose options are data, and the DataDecision a Decide puts in Memory for it."
type: reference
area: trains
package: Trax.Core
namespace: Trax.Core.Decisions
source:
  - Trax.Core/src/Trax.Core/Decisions/DataQuestion.cs
  - Trax.Core/src/Trax.Core/Decisions/DataOption.cs
  - Trax.Core/src/Trax.Core/Decisions/DataQuestionKind.cs
  - Trax.Core/src/Trax.Core/Decisions/DataDecision.cs
parent: Train Methods
grand_parent: SDK Reference
nav_order: 16
---

# DataQuestion

A question whose options are data rather than the members of an enum, for a decision declared outside C#, such as
one a host reads from a file when it starts. A [Decide](/docs/sdk-reference/train-methods/decide) asks it with
`Ask`, and puts the answer in Memory as a `DataDecision`.

## Signatures

```csharp fragment
namespace Trax.Core.Decisions;

public sealed record DataQuestion(
    DataQuestionKind Kind,
    string Key,
    string Asking,
    IReadOnlyList<DataOption> Options
)
{
    public double RequireConfidence { get; init; }
    public string? DecidedBy { get; init; }
    public IReadOnlyList<string> Problems();
    public Question ToQuestion();
    public string Fingerprint(Type state);
}

public sealed record DataOption(string Name, string? Description = null, double? RequireConfidence = null);

public enum DataQuestionKind
{
    Choice,
    YesNo,
    Score,
}

public sealed record DataDecision(
    string Key,
    string Choice,
    double Confidence,
    bool Unsure,
    IReadOnlyDictionary<string, double>? Probabilities,
    string? Model
)
{
    public double? Score { get; init; }
}
```

## Members

### DataQuestion

| Member | Description |
|---|---|
| `Kind` | What kind of answer it asks for: `Choice` (one option, a `ChoiceAnswer`), `YesNo` (the probability of yes, a `YesNoAnswer`) or `Score` (a place on the options as levels, lowest first, a `ScoreAnswer`) |
| `Key` | The key it is asked under: 1 to `QuestionKey.MaxLength` (100) ASCII letters, digits, `_`, `-` or `.` |
| `Asking` | What is being asked, in words. A model sees only this and the options. |
| `Options` | The options of a choice (at least one); the levels of a score, lowest first (at least two); or, for a yes/no question, up to one each named `Yes` and `No`, to say what each means and set its bar |
| `RequireConfidence` | The confidence, 0 to 1, below which an answer is marked `Unsure`, for every option that sets none. Defaults to 0. |
| `DecidedBy` | The key of a keyed `IDecider` in the container (`AddKeyedSingleton<IDecider, T>(key)`), or null for the registered `IDecider` |
| `Problems()` | What is wrong with the declaration, each phrased for whoever has to fix it; empty when it can be asked |
| `ToQuestion()` | The `ChoiceQuestion`, `YesNoQuestion` or `ScoreQuestion` the decider is handed. Throws `InvalidOperationException` when `Problems()` has any. |
| `Fingerprint(Type state)` | The fingerprint a `Decide` about `state` records when it asks this question, computed without running anything. Covers the step, the state's type, the kind, the key, the words and each option's name and description; not the bars, `DecidedBy`, the state's value or the model. Throws as `ToQuestion` does. |

### DataOption

| Member | Description |
|---|---|
| `Name` | The name an answer uses, under the same rules as `Key`. A yes/no question's options are `Yes` and `No`. |
| `Description` | What the option means, as the decider is told it |
| `RequireConfidence` | The bar for this option, overriding the question's. Give the option with the gravest consequence the highest. |

### DataDecision

| Member | Description |
|---|---|
| `Key` | The question's `Key` |
| `Choice` | The option the answer comes to: the chosen option, the level a score rounds to (halves up), or `Yes` or `No` by which side of 0.5 the probability of yes falls (0.5 is `Yes`) |
| `Confidence` | How sure the decider was of `Choice`. For a yes/no question, the probability of the side chosen. |
| `Unsure` | `Confidence` is below the bar of the chosen option (its own, else the question's). The decision is still made and recorded; what an unsure decision does is the train's to say. |
| `Probabilities` | Each option's probability by name, when the decider gave them; both sides for a yes/no question |
| `Score` | A score's position from 0 (the lowest level); null for the other kinds |
| `Model` | The model that decided, or null for a decider that is not one |

## Behavior

- **Asked as a typed question is.** The decider is handed the same question a typed one with that key, those words
  and those options would get, so the two have the same fingerprint, and the answer goes through the same checks,
  observer reports, replay and shadows. The observer's `DecisionMade.QuestionType` is `DataDecision`.
- **Alone in its `Decide`.** Memory holds one `DataDecision` at a time, so a `Decide` that asks a data question asks
  nothing else, and asks one data question.
- **`Ask(DataQuestion)`** is vetted when the chain is read: a question with `Problems()` refuses the chain, and at run
  time for a host that skips the check.
- **`Ask(Func<TState, DataQuestion>)`** builds the question from the state when the step runs. The startup check sees
  only that the step decides from `TState` and puts a `DataDecision` in Memory. A built question with `Problems()`,
  or a `DecidedBy` key nothing is registered under, fails the run `Permanent`; whatever the function throws fails the
  step as a junction's failure does.
- An answer that names no option, a confidence or probability outside 0 to 1, or a score off the levels fails the run
  `Transient`, as for a typed question. An answer that fits but is below its bar is a decision with `Unsure` set.

## Example

```csharp compile
using Trax.Core.Decisions;
using Trax.Core.Functional;
using Trax.Core.Junction;
using Trax.Effect.Services.ServiceTrain;

public record SupportTicket(string Id, string Message);

public record TicketRouting(string Team, bool NeedsPerson);

public class RouteByDecision : Junction<DataDecision, TicketRouting>
{
    public override Task<TicketRouting> Run(DataDecision decision) =>
        Task.FromResult(new TicketRouting(decision.Choice, decision.Unsure));
}

public class RouteTicketTrain : ServiceTrain<SupportTicket, TicketRouting>
{
    private static readonly DataQuestion TicketRoute = new(
        DataQuestionKind.Choice,
        "ticket-route",
        "Which team should handle this support ticket?",
        [
            new DataOption("Refund", "The customer wants their money back.", RequireConfidence: 0.7),
            new DataOption("Escalate", "An outage, a security problem or a legal threat."),
            new DataOption("SelfServe", "A how-to question the help centre already answers."),
        ]
    )
    {
        RequireConfidence = 0.5,
    };

    protected override Task<Either<Exception, TicketRouting>> Junctions() =>
        Decide<SupportTicket>(q => q.Ask(TicketRoute)).Chain<RouteByDecision>().Resolve();
}
```

## See also

- [Decide](/docs/sdk-reference/train-methods/decide), which asks it
- [Decisions](/docs/core/decisions#questions-whose-options-are-data), what a data question is for
- [IDecider](/docs/sdk-reference/train-methods/i-decider), the questions and answers a decider sees
- [Decision replay and state hash rules](/docs/core/decision-replay#fingerprint), what the fingerprint covers
