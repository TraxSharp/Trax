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
