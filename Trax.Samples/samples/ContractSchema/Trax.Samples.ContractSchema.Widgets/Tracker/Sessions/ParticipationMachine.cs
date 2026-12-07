using System.Text.Json.Nodes;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;
using static Trax.StateMachine.Rules;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>
/// One caller's part in one session: <c>Listed → Joined ⇄ Left</c>, contributing while joined. It
/// is the caller's own instance, so the events it lists for them, its <c>availableEvents</c>, are
/// what Tracker's <c>Session.actions</c> shows. It is not served on the trax schema: Tracker's
/// contract is the only way in.
/// </summary>
public sealed class ParticipationMachine : Machine<ParticipationState, ParticipationTrigger>
{
    /// <summary>The machine's name.</summary>
    public const string MachineName = "participation";

    protected override void Configure(IMachineBuilder<ParticipationState, ParticipationTrigger> m)
    {
        m.Id(MachineName)
            .Version(1)
            .StartsAt(ParticipationState.Listed, () => new JsonObject())
            .Start<ParticipationStart>(s => s.Reduce(Keep()).AnyAuthenticated())
            .Get(r => r.OwnerOnly())
            .Watch(r => r.OwnerOnly());

        m.In(ParticipationState.Listed)
            .Context()
            .On(ParticipationTrigger.Join)
            .AnyAuthenticated()
            .To(ParticipationState.Joined);

        m.In(ParticipationState.Joined)
            .Context()
            .On(ParticipationTrigger.Contribute)
            .AnyAuthenticated()
            .To(ParticipationState.Joined)
            .On(ParticipationTrigger.Leave)
            .AnyAuthenticated()
            .To(ParticipationState.Left);

        m.In(ParticipationState.Left)
            .Context()
            .On(ParticipationTrigger.Join)
            .AnyAuthenticated()
            .To(ParticipationState.Joined);
    }
}
