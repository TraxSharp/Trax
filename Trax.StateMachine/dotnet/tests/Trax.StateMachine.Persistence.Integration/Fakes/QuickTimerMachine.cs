using System.Text.Json.Nodes;

namespace Trax.StateMachine.Persistence.Integration.Fakes;

/// <summary>
/// A user's machine whose <c>Waiting</c> moves on to <c>Done</c> after <see cref="WaitFor"/>, a timer short enough for a
/// test to wait out: <c>Idle -Wait-&gt; Waiting -(2 s)-&gt; Done</c>.
/// </summary>
public sealed class QuickTimerMachine : Machine<QuickTimerState, QuickTimerTrigger>
{
    public const string Id = "quick-timer";

    public static readonly TimeSpan WaitFor = TimeSpan.FromSeconds(2);

    protected override void Configure(IMachineBuilder<QuickTimerState, QuickTimerTrigger> m)
    {
        m.Id(Id).Version(1).StartsAt(QuickTimerState.Idle, () => new JsonObject());
        m.In(QuickTimerState.Idle).Context().On(QuickTimerTrigger.Wait).To(QuickTimerState.Waiting);
        m.In(QuickTimerState.Waiting).Context().After(WaitFor).GoTo(QuickTimerState.Done);
        m.In(QuickTimerState.Done).Context();
    }
}
