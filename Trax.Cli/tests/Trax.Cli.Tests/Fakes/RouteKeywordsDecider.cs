using Trax.Core.Decisions;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Cli.Tests.Fakes;

/// <summary>
/// A rule decider <c>trax machine eval --decider</c> loads from this assembly: a refund when the text says refund, an
/// escalation when it says down, else a how-to. It names its own model on every answer.
/// </summary>
public sealed class RouteKeywordsDecider : IDecider
{
    public const string Model = "route-keywords-1";

    public Task<DecisionResult> Decide(DecisionRequest request, CancellationToken cancellationToken)
    {
        var text = ((DecisionAbout)request.State).About;
        var choice =
            text.Contains("refund", StringComparison.Ordinal) ? "Refund"
            : text.Contains("down", StringComparison.Ordinal) ? "Escalate"
            : "SelfServe";
        var confidence = string.Equals(text, "hello", StringComparison.Ordinal) ? 0.2 : 0.9;
        return Task.FromResult(
            new DecisionResult(
                request.Questions.ToDictionary(
                    q => q.Key,
                    _ => (Answer)(new ChoiceAnswer(choice, confidence) { Model = Model }),
                    StringComparer.Ordinal
                )
            )
        );
    }
}
