---
title: RuleDecider
description: "Reference for RuleDecider, a decider written as plain rules, one per question, for decisions that are policy rather than judgement."
type: reference
area: trains
package: Trax.Core
namespace: Trax.Core.Decisions
source:
  - Trax.Core/src/Trax.Core/Decisions/RuleDecider.cs
parent: Train Methods
grand_parent: SDK Reference
nav_order: 17
---

# RuleDecider

An [IDecider](/docs/sdk-reference/train-methods/i-decider) written as plain rules, for decisions that are policy
rather than judgement. Each rule answers one question, identified by the type the question is about, and is always
sure of its answer.

## Signature

```csharp fragment
namespace Trax.Core.Decisions;

public sealed class RuleDecider : IDecider
{
    public RuleDecider Choice<TState, TTrack>(Func<TState, TTrack> rule) where TTrack : struct, Enum;
    public RuleDecider Score<TState, TLevel>(Func<TState, TLevel> rule) where TLevel : struct, Enum;
    public RuleDecider YesNo<TState, TQuestion>(Func<TState, bool> rule);
    public Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken);
}
```

## Members

| Method | Answers | With |
|---|---|---|
| `Choice<TState, TTrack>(rule)` | the choice between the members of `TTrack` | a `ChoiceAnswer` naming the member the rule returns, confidence 1 |
| `Score<TState, TLevel>(rule)` | the score on the levels of `TLevel` | a `ScoreAnswer` at the position of the level the rule returns, confidence 1 |
| `YesNo<TState, TQuestion>(rule)` | the yes/no question `TQuestion` | a `YesNoAnswer` of 1 for `true`, 0 for `false` |

`TState` is the type the rule reads: the state the `Decide`, `Switch`, `Gate` or `Scale` decides from.

## Behavior

- Each rule is keyed by `QuestionKey.For` of the type it answers, so it answers that question in every train and every
  step that asks it.
- Adding a second rule for the same type throws `ArgumentException`.
- A question with no rule throws `InvalidOperationException` (`RuleDecider has no rule for the question '<key>'`), and
  so does a state of a different type than the rule takes. Either fails the run: a rule table that does not cover a
  question has not decided it.
- It does not answer a [data question](/docs/sdk-reference/train-methods/data-question), whose key is not a type's.

## Example

```csharp compile
using Trax.Core.Decisions;

public record CreditApplication(int CreditScore, decimal DebtToIncome);

[Asks("How should this credit application be decided?")]
public enum CreditOutcome
{
    Approve,
    Decline,
    Review,
}

[Asks("Is the debt too high to lend more?")]
public sealed class DebtTooHigh;

public static class CreditRules
{
    public static RuleDecider Create() =>
        new RuleDecider()
            .Choice<CreditApplication, CreditOutcome>(application =>
                application.CreditScore switch
                {
                    >= 740 => CreditOutcome.Approve,
                    < 580 => CreditOutcome.Decline,
                    _ => CreditOutcome.Review,
                }
            )
            .YesNo<CreditApplication, DebtTooHigh>(application => application.DebtToIncome > 0.5m);
}
```

## See also

- [Write a decider](/docs/core/write-a-decider#write-policy-as-rules), to register one
- [CascadingDecider](/docs/sdk-reference/train-methods/cascading-decider), to put rules or a model in front of another decider
- [IDecider](/docs/sdk-reference/train-methods/i-decider)
