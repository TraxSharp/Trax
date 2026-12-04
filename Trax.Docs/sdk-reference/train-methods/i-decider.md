---
title: IDecider
description: "Reference for IDecider, the interface every decider implements, with the questions it is handed, the answers it returns and IVetsQuestions."
type: reference
area: trains
package: Trax.Core
namespace: Trax.Core.Decisions
source:
  - Trax.Core/src/Trax.Core/Decisions/IDecider.cs
  - Trax.Core/src/Trax.Core/Decisions/DecisionRequest.cs
  - Trax.Core/src/Trax.Core/Decisions/DecisionResult.cs
  - Trax.Core/src/Trax.Core/Decisions/Question.cs
  - Trax.Core/src/Trax.Core/Decisions/ChoiceQuestion.cs
  - Trax.Core/src/Trax.Core/Decisions/ScoreQuestion.cs
  - Trax.Core/src/Trax.Core/Decisions/YesNoQuestion.cs
  - Trax.Core/src/Trax.Core/Decisions/Criterion.cs
  - Trax.Core/src/Trax.Core/Decisions/Answer.cs
  - Trax.Core/src/Trax.Core/Decisions/ChoiceAnswer.cs
  - Trax.Core/src/Trax.Core/Decisions/ScoreAnswer.cs
  - Trax.Core/src/Trax.Core/Decisions/YesNoAnswer.cs
  - Trax.Core/src/Trax.Core/Decisions/IVetsQuestions.cs
  - Trax.Core/src/Trax.Core/Decisions/DeclaredQuestions.cs
parent: Train Methods
grand_parent: SDK Reference
nav_order: 15
---

# IDecider

The interface a [Decide](/docs/sdk-reference/train-methods/decide), [Switch](/docs/sdk-reference/train-methods/switch),
[Gate](/docs/sdk-reference/train-methods/gate) or [Scale](/docs/sdk-reference/train-methods/scale) asks. It is handed
one state and the questions about it, and returns one answer per question. Trax turns the train's typed declaration
into these questions and the answers back into typed decisions, so a decider never sees a .NET type it must
understand.

## Signatures

```csharp fragment
namespace Trax.Core.Decisions;

public interface IDecider
{
    Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken);
}

public sealed record DecisionRequest(string Train, object State, IReadOnlyList<Question> Questions);
public sealed record DecisionResult(IReadOnlyDictionary<string, Answer> Answers);

public abstract record Question(string Key, string Instructions);
public sealed record ChoiceQuestion(string Key, string Instructions, IReadOnlyList<Criterion> Options) : Question(Key, Instructions);
public sealed record ScoreQuestion(string Key, string Instructions, IReadOnlyList<Criterion> Levels) : Question(Key, Instructions);
public sealed record YesNoQuestion(string Key, string Instructions, string? Yes, string? No) : Question(Key, Instructions);
public sealed record Criterion(string Name, string? Description);

public abstract record Answer
{
    public string? Model { get; init; }
}
public sealed record ChoiceAnswer(string Choice, double Confidence = 1.0, IReadOnlyDictionary<string, double>? Probabilities = null) : Answer;
public sealed record ScoreAnswer(double Score, double Confidence = 1.0, IReadOnlyList<double>? Probabilities = null) : Answer;
public sealed record YesNoAnswer(double Probability) : Answer;

public interface IVetsQuestions
{
    IEnumerable<string> Problems(DeclaredQuestions declared);
}

public sealed record DeclaredQuestions(string Train, string Step, Type State, IReadOnlyList<Question> Questions);
```

## Members

### The request

| Type | Member | Description |
|---|---|---|
| `DecisionRequest` | `Train` | The name of the train asking, for logging |
| | `State` | The value the questions are about. The live decider is handed the instance in the run's Memory and reads it without changing it; a shadow is handed a copy of its own, made through JSON. |
| | `Questions` | The questions, each with a key unique within the request |
| `Question` | `Key` | Identifies the question in the answers: `QuestionKey.For` of the type it is about, or a data question's `Key`. Not hidden from a model; an adapter may send it as the question's id. |
| | `Instructions` | What is being asked, in words |
| `ChoiceQuestion` | `Options` | The options, one of which is the answer |
| `ScoreQuestion` | `Levels` | The levels, lowest first |
| `YesNoQuestion` | `Yes`, `No` | What a yes and a no mean, when the question alone does not say |
| `Criterion` | `Name` | The name an answer uses: an enum member's name, or a data option's name |
| | `Description` | What the option or level means, from `[Description]` or the data option |

### The answers

| Question | Answer | Members |
|---|---|---|
| `ChoiceQuestion` | `ChoiceAnswer` | `Choice`, one of the options' `Name`; `Confidence`, 0 to 1, defaulting to 1; `Probabilities`, each option's by name, when the decider has them |
| `ScoreQuestion` | `ScoreAnswer` | `Score`, from 0 (the first level) to one less than the number of levels, and may fall between levels; `Confidence`; `Probabilities`, in level order |
| `YesNoQuestion` | `YesNoAnswer` | `Probability` of yes. There is no separate confidence. |

Every answer has `Model`: the model and version that answered, or null for a decider that is not a model.
`DecisionResult.Answers` holds one answer per question, keyed by `Question.Key`.

### IVetsQuestions

A decider that can tell from the declaration alone that it cannot answer a question implements `IVetsQuestions`.
When a chain is read, each decider a step names, the live one and each shadow, is looked up as the run would find it
and handed the step's `DeclaredQuestions`:

| Member | Description |
|---|---|
| `Train` | The train declaring the questions |
| `Step` | The step that asks them, such as `Switch<Order, Fulfilment>` |
| `State` | The declared type of the state |
| `Questions` | The questions, as the decider will be asked them |

Each string `Problems` returns refuses the chain, so the startup check reports it before the host takes traffic.

## Behavior

- A decider is found the way a junction input is: in Memory, then in the container. One registration serves every
  decision in every train; `DecidedBy<TDecider>()` names another for one step, and a data question's `DecidedBy`
  names a keyed one.
- An answer that does not fit its question (an option not offered, a confidence or probability outside 0 to 1, a
  score off the levels, the wrong kind) or a question left unanswered fails the run `Transient`.
- Throwing fails the run with the decider's exception and its failure class. An error is not a decision, so no track
  is taken on its behalf.
- No decider is asked to decide while a chain is read. A decider the container can build only inside a request scope
  is not vetted, and refuses at run time instead.

## Example

```csharp compile
using Trax.Core.Decisions;

public sealed class KeywordDecider : IDecider
{
    public Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken)
    {
        var text = request.State.ToString() ?? "";
        var urgent = text.Contains("outage", StringComparison.OrdinalIgnoreCase);

        var answers = new Dictionary<string, Answer>(StringComparer.Ordinal);
        foreach (var question in request.Questions)
            answers[question.Key] = question switch
            {
                ChoiceQuestion choice => new ChoiceAnswer(choice.Options[urgent ? 0 : choice.Options.Count - 1].Name, 0.6),
                YesNoQuestion => new YesNoAnswer(urgent ? 0.9 : 0.1),
                ScoreQuestion score => new ScoreAnswer(urgent ? score.Levels.Count - 1 : 0, 0.6),
                _ => throw new InvalidOperationException($"Cannot answer '{question.Key}'."),
            };

        return Task.FromResult(new DecisionResult(answers));
    }
}
```

## See also

- [Write a decider](/docs/core/write-a-decider), to implement, register and vet one
- [Decisions](/docs/core/decisions), how deciders, questions and routing fit together
- [RuleDecider](/docs/sdk-reference/train-methods/rule-decider), [CascadingDecider](/docs/sdk-reference/train-methods/cascading-decider) and [ScriptedDecider](/docs/sdk-reference/train-methods/scripted-decider), the deciders Trax.Core ships
- [Decision replay and state hash rules](/docs/core/decision-replay), for `IDecisionObserver`, `IDecisionReplay` and their records
