namespace Trax.StateMachine.Tests.Client;

/// <summary>
/// A clock that reads one instant, a transcript's <c>now</c>, and waits on real time: the controller waits its retry
/// delays on the same clock, which a paused fake would never let pass.
/// </summary>
internal sealed class FixedNow(DateTimeOffset at) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => at;
}
