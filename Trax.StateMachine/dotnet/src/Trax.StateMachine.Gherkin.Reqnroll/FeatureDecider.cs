using Trax.Effect.Services.ServiceTrain;

namespace Trax.StateMachine.Gherkin.Reqnroll;

/// <summary>
/// The decider a host under feature test registers (<see cref="TraxFeatures.Decider"/>). A decision is asked when its
/// state is entered, before the scenario's When says which outcome it takes, so an asking waits for that When: it is
/// found by the run asking it, whose instance belongs to one scenario, and is answered when that scenario's When names
/// the outcome, from the scenario's <see cref="IFeatureAnswers"/>. An asking no scenario owns gets no answer, so its run
/// fails rather than route on a guess.
/// </summary>
internal sealed class FeatureDecider : Trax.Core.Decisions.IDecider
{
    internal static FeatureDecider Instance { get; } = new();

    private readonly Lock _gate = new();
    private readonly List<HostDriver> _scenarios = [];

    private FeatureDecider() { }

    /// <summary>A scenario starts: the askings of its instances are its to answer.</summary>
    internal void Join(HostDriver scenario)
    {
        lock (_gate)
            _scenarios.Add(scenario);
    }

    /// <summary>A scenario ends: it answers nothing more.</summary>
    internal void Leave(HostDriver scenario)
    {
        lock (_gate)
            _scenarios.Remove(scenario);
    }

    public async Task<Trax.Core.Decisions.DecisionResult> Decide(
        Trax.Core.Decisions.DecisionRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        // The run asking: its id is the token its instance waits on, which names the instance and so the scenario.
        if (CurrentRun.Metadata?.ExternalId is not { } token)
            return Unanswered;
        List<HostDriver> scenarios;
        lock (_gate)
            scenarios = [.. _scenarios];
        foreach (var scenario in scenarios)
        {
            Guid? waiting;
            try
            {
                waiting = await scenario.Waiting(token).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // A scenario left undisposed on a host that has stopped owns nothing on this one.
                continue;
            }
            if (waiting is not { } instance)
                continue;
            var answer = await scenario.Asked(instance, cancellationToken).ConfigureAwait(false);
            return answer is null
                ? Unanswered
                : new Trax.Core.Decisions.DecisionResult(
                    request.Questions.ToDictionary(q => q.Key, _ => answer, StringComparer.Ordinal)
                );
        }
        return Unanswered;
    }

    private static Trax.Core.Decisions.DecisionResult Unanswered =>
        new(new Dictionary<string, Trax.Core.Decisions.Answer>(StringComparer.Ordinal));
}
