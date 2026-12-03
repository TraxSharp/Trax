using Trax.Core.Decisions;

namespace Trax.Cli.Tests.Fakes;

/// <summary>
/// A second decider in this assembly, so <c>trax machine eval --decider</c> has to be told which one to ask. It answers
/// nothing.
/// </summary>
public sealed class RefusingDecider : IDecider
{
    public Task<DecisionResult> Decide(
        DecisionRequest request,
        CancellationToken cancellationToken
    ) => throw new InvalidOperationException("This decider is never asked.");
}
