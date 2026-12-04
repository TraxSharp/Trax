---
title: CascadingDecider
description: "Reference for CascadingDecider, which asks a fast decider first and a slower one only the questions the first was unsure of or answered badly."
type: reference
area: trains
package: Trax.Core
namespace: Trax.Core.Decisions
source:
  - Trax.Core/src/Trax.Core/Decisions/CascadingDecider.cs
parent: Train Methods
grand_parent: SDK Reference
nav_order: 18
---

# CascadingDecider

An [IDecider](/docs/sdk-reference/train-methods/i-decider) that asks a fast decider every question first, and a
slower one only the questions the first was unsure of, answered badly or left unanswered. The usual shape is a typed
decision model in front of a large language model.

## Signature

```csharp fragment
namespace Trax.Core.Decisions;

public sealed class CascadingDecider : IDecider, IVetsQuestions
{
    public CascadingDecider(
        IDecider first,
        IDecider then,
        double escalateBelow = 0.8,
        double unsureAbove = 0.2,
        double unsureBelow = 0.8,
        ILogger? logger = null
    );
    public Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken);
    public IEnumerable<string> Problems(DeclaredQuestions declared);
}
```

## Parameters

| Parameter | Default | Description |
|---|---|---|
| `first` | | The decider asked first |
| `then` | | The decider asked about whatever `first` was unsure of |
| `escalateBelow` | 0.8 | A choice or score whose confidence is below it is escalated |
| `unsureAbove`, `unsureBelow` | 0.2, 0.8 | A yes/no whose probability lies strictly between the two is escalated |
| `logger` | null | Told when the first decider fails and every question is escalated |

## Behavior

- A question is escalated when its confidence or probability is in the bands above or is not a number, when `first`
  did not answer it, or when its answer does not fit the question: an option it was not offered, a score off the
  levels, a confidence or probability outside 0 to 1, or another kind of answer.
- Only the escalated questions are sent to `then`, in one request, and its answers replace the first's.
- If `first` throws, every question goes to `then`. Cancellation passes straight through.
- If `then` throws, the cascade throws, and the run fails.
- The switch's own bars and fallback tracks still apply to whatever the cascade returns.
- `Problems` returns what either tier finds wrong, when it implements `IVetsQuestions`, so the startup check vets the
  declaration against both.
- The constructor throws `ArgumentNullException` for a null tier, and `ArgumentException` when a bound is not between
  0 and 1 or `unsureAbove` is above `unsureBelow`.

## Example

```csharp compile
using Trax.Core.Decisions;

public static class TriageDeciders
{
    // The small model settles what it is sure of; the large one gets the rest.
    public static IDecider Cascade(IDecider smallModel, IDecider largeModel) =>
        new CascadingDecider(
            first: smallModel,
            then: largeModel,
            escalateBelow: 0.9,
            unsureAbove: 0.1,
            unsureBelow: 0.9
        );
}
```

## See also

- [Write a decider](/docs/core/write-a-decider#escalate-to-a-second-decider), with a model as the first tier
- [Decisions](/docs/core/decisions#escalating-what-the-fast-decider-is-unsure-of)
- [RuleDecider](/docs/sdk-reference/train-methods/rule-decider) and [ScriptedDecider](/docs/sdk-reference/train-methods/scripted-decider)
