---
title: ScriptedDecider
description: "Reference for ScriptedDecider, a decider whose answers are written in advance and which keeps every request it is asked, for tests and local runs."
type: reference
area: trains
package: Trax.Core
namespace: Trax.Core.Decisions
source:
  - Trax.Core/src/Trax.Core/Decisions/ScriptedDecider.cs
parent: Train Methods
grand_parent: SDK Reference
nav_order: 19
---

# ScriptedDecider

An [IDecider](/docs/sdk-reference/train-methods/i-decider) whose answers are written in advance, for testing a
train's decisions without a model and for running one locally before a model is wired up. It keeps every request it
is asked, so a test can check what a model would have been shown.

## Signature

```csharp fragment
namespace Trax.Core.Decisions;

public sealed class ScriptedDecider : IDecider
{
    public IReadOnlyList<DecisionRequest> Requests { get; }
    public CancellationToken LastToken { get; }
    public ScriptedDecider Choose<TTrack>(TTrack choice, double confidence = 1.0, IReadOnlyDictionary<TTrack, double>? probabilities = null, string? model = null) where TTrack : struct, Enum;
    public ScriptedDecider Score<TLevel>(double score, double confidence = 1.0, string? model = null) where TLevel : struct, Enum;
    public ScriptedDecider YesNo<TQuestion>(double probability, string? model = null);
    public ScriptedDecider Answer(string key, Func<DecisionRequest, Answer?> answer);
    public ScriptedDecider Throws(Exception failure);
    public Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken);
}
```

## Members

| Member | Description |
|---|---|
| `Choose<TTrack>(choice, ...)` | Answers the choice about `TTrack` with `choice` |
| `Score<TLevel>(score, ...)` | Answers the score on `TLevel` with the position `score`, from 0 (the lowest level) |
| `YesNo<TQuestion>(probability, ...)` | Answers the yes/no question `TQuestion` with the probability of yes |
| `Answer(key, answer)` | Answers the question under `key` however `answer` says, including with an answer that does not fit, to test how a train refuses one. `key` is `QuestionKey.For<T>()`, or a data question's or lexicon decision's name. |
| `Throws(failure)` | Fails every request with `failure`, as an unavailable model would |
| `Requests` | Every request asked so far, in order, as a copy taken when it is read. Safe to read while shadows ask it from other threads. |
| `LastToken` | The cancellation token of the most recent request |

## Behavior

- A later answer for the same key replaces the earlier one.
- A question it has no answer for is left unanswered, which fails the run `Transient`, as a model that skipped a
  question would.
- `Throws` takes precedence over every answer: the request is recorded, then fails.

## Example

```csharp compile
using Trax.Core.Decisions;

[Asks("Which queue should this order go to?")]
public enum OrderQueue
{
    Standard,
    Priority,
}

public static class OrderDeciders
{
    public static ScriptedDecider AlwaysPriority() =>
        new ScriptedDecider().Choose(OrderQueue.Priority, confidence: 0.92, model: "scripted");
}
```

## See also

- [Test a train's decisions](/docs/core/test-train-decisions), which uses it
- [IDecider](/docs/sdk-reference/train-methods/i-decider), [RuleDecider](/docs/sdk-reference/train-methods/rule-decider) and [CascadingDecider](/docs/sdk-reference/train-methods/cascading-decider)
