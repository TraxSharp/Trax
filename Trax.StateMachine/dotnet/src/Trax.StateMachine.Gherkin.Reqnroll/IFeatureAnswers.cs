namespace Trax.StateMachine.Gherkin.Reqnroll;

/// <summary>
/// Where the bindings get the answer a decision gives in a scenario run against a host. By default every decision is
/// answered from the When that names its outcome, so a run proves the routing and never the judgment;
/// <see cref="TraxFeatureDriverOptions.Answers"/> puts another source, such as answers recorded from a live decider, in
/// its place for one decision.
/// </summary>
public interface IFeatureAnswers
{
    /// <summary>
    /// The answer to <paramref name="asking"/>, or null to give none, which fails the run as a decider that skipped
    /// the question would, so the state takes its failed outcome.
    /// </summary>
    ValueTask<Trax.Core.Decisions.Answer?> Answer(
        FeatureAsking asking,
        CancellationToken cancellationToken
    );
}
