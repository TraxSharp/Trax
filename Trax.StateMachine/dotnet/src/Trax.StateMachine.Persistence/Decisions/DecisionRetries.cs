using Trax.Core.Exceptions;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// Which failed runs of <see cref="IDecideTrain"/> are asked again rather than ended, how often, and how long apart. A
/// decider that throws (an outage, a throttle, a timeout) is expected to answer later, so its run is requeued through
/// the work queue and the deciding state keeps waiting. Trax's own refusals, recorded as a
/// <see cref="TrainException"/> (an answer that does not fit, a decider key nothing is registered under, a guess the
/// decision refuses), and anything classified <see cref="FailureClass.Permanent"/> fail the same way every time, so
/// they end the run and the state takes its failed outcome.
/// </summary>
internal static class DecisionRetries
{
    /// <summary>The most runs one asking gets: the first, then four retries. The last failure is the outcome.</summary>
    internal const int MaxRuns = 5;

    /// <summary>The wait before the first retry, doubled with each one, up to <see cref="MaxBackoff"/>.</summary>
    internal static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(5);

    /// <summary>The longest wait between two runs of one asking.</summary>
    internal static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    /// <summary>Whether a failed run of <paramref name="trainName"/> that recorded this failure is asked again.</summary>
    internal static bool Retries(
        string? trainName,
        string? failureException,
        FailureClass failureClass
    ) =>
        string.Equals(trainName, DeclaredDecision.Train, StringComparison.Ordinal)
        && failureClass != FailureClass.Permanent
        && !string.Equals(failureException, nameof(TrainException), StringComparison.Ordinal);

    /// <summary>How long the run after the <paramref name="failed"/>th failed one waits.</summary>
    internal static TimeSpan Backoff(int failed)
    {
        var backoff = FirstBackoff * Math.Pow(2, Math.Clamp(failed - 1, 0, 16));
        return backoff < MaxBackoff ? backoff : MaxBackoff;
    }
}
