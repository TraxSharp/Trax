---
title: "16.2 The questions"
description: "Chapter 16 of the Trax book, section 2: The questions."
type: tutorial
area: general
parent: "16. Refunding a return"
grand_parent: The Trax book
nav_order: 2
snippet_context: none
follows: book/refunding-a-return/refunds-and-email
---

# 16.2 The questions

The fraud check in chapter 5 asked one yes-or-no question. The refund asks two, about the same
case: which of two things went wrong, and whether to pay now.

The case is what both questions are asked about. A retry replays an answer only when the case it
would ask about hashes the same as the one the answer was given for, so the case holds nothing that
changes between attempts.

`Shopfront.Core/Trains/RefundReturn/Models/RefundCase.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Models/RefundCase.cs
namespace Shopfront.Trains.RefundReturn.Models;

// What the questions are asked about. A retry replays an answer only when this hashes the same,
// so it holds nothing that changes between attempts: no clock, no counter.
public sealed record RefundCase(
    Guid OrderId,
    string CustomerId,
    string Reason,
    decimal Paid,
    string TransactionId
);
```

The first question is a choice. An enum marked `[Asks]` is the question; each member is an answer,
and its `[Description]` is what the decider is told it means.

`Shopfront.Core/Trains/RefundReturn/Models/WhatWentWrong.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Models/WhatWentWrong.cs
using System.ComponentModel;
using Trax.Core.Decisions;

namespace Shopfront.Trains.RefundReturn.Models;

[Asks("Why is the customer sending this order back?")]
public enum WhatWentWrong
{
    [Description("It arrived broken, late or not as ordered.")]
    OurMistake,

    [Description("It arrived as ordered and the customer no longer wants it.")]
    ChangedMind,
}
```

The second is a yes-or-no question, a marker class with the question and what each answer means.

`Shopfront.Core/Trains/RefundReturn/Models/RefundWithoutACheck.cs`:

```csharp compile=app file=Shopfront.Core/Trains/RefundReturn/Models/RefundWithoutACheck.cs
using Trax.Core.Decisions;

namespace Shopfront.Trains.RefundReturn.Models;

[Asks(
    "Can this refund be paid without a person checking it first?",
    Yes = "Pay it now: the amount is small and the reason is clear.",
    No = "A person checks it first."
)]
public sealed class RefundWithoutACheck;
```

## The return reader

A decider answers a train's questions. A real shop would register a model here: the questions
already carry everything a model needs, the words, the options and what each one means. The shop
uses a stand-in that reads the reason for a word that means the order went wrong, and pays
without a check up to 100.

`Shopfront.Core/Returns/ReturnReader.cs`:

```csharp compile=app file=Shopfront.Core/Returns/ReturnReader.cs
using Shopfront.Trains.RefundReturn.Models;
using Trax.Core.Decisions;

namespace Shopfront.Returns;

// Reads a return's reason and answers the refund's two questions. It stands in for a model: a
// real shop registers one here, and the refund does not change. It reads only the case it is
// handed, so the same case always gets the same answers.
public sealed class ReturnReader : IDecider
{
    public const string ModelName = "shopfront-return-reader";

    private static readonly string[] OurMistakes =
    [
        "broken",
        "damaged",
        "cracked",
        "wrong",
        "late",
        "missing",
    ];

    public Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken)
    {
        var refund = (RefundCase)request.State;
        var reason = refund.Reason.ToLowerInvariant();
        var ourMistake = OurMistakes.Any(word => reason.Contains(word, StringComparison.Ordinal));

        var answers = new Dictionary<string, Answer>(StringComparer.Ordinal);
        foreach (var question in request.Questions)
            answers[question.Key] = question switch
            {
                ChoiceQuestion => new ChoiceAnswer(
                    (ourMistake ? WhatWentWrong.OurMistake : WhatWentWrong.ChangedMind).ToString(),
                    ourMistake ? 0.92 : 0.81
                )
                {
                    Model = ModelName,
                },
                YesNoQuestion => new YesNoAnswer(refund.Paid <= 100m ? 0.93 : 0.35)
                {
                    Model = ModelName,
                },
                _ => throw new InvalidOperationException(
                    $"The return reader cannot answer {question.Key}."
                ),
            };
        return Task.FromResult(new DecisionResult(answers));
    }
}
```

- **One call, every question.** `Decide` asks both questions together, so the decider gets them
  in one request, as a model would in one prompt.
- **`Model`** names what answered. The run's decisions record it beside each answer, and the
  console shows it.
- **It answers the same case the same way.** That is what a replay relies on: an answer recorded
  for this case is the answer this decider would give again. A model need not, which is the reason
  answers are recorded at all.

## SDK Reference

> [Decisions](/docs/core/decisions) | [IDecider](/docs/sdk-reference/train-methods/i-decider) | [Decide](/docs/sdk-reference/train-methods/decide)

---

Next: [16.3 The train](/docs/book/refunding-a-return/the-train)
