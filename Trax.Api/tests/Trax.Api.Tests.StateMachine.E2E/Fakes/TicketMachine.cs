using System.Text.Json.Nodes;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;
using static Trax.StateMachine.Rules;

namespace Trax.Api.StateMachine.E2E.Fakes;

/// <summary>
/// A machine with an enum in its context and in an event's input, for how an enum is spelled on the wire, and with
/// events a caller may or may not send now: from <c>Open</c> and <c>Triaged</c>, <c>Cancel</c> requires
/// <see cref="CancelRole"/>, and <c>Close</c> is open to any caller but guarded on the title not being empty.
/// </summary>
public class TicketMachine : Machine<TicketState, TicketTrigger>
{
    public const string MachineId = "ticket";

    /// <summary>The role <c>Cancel</c> requires, which Alice's key carries and Bob's and Carol's do not.</summary>
    public const string CancelRole = WizardMachine.ApproverRole;

    protected override void Configure(IMachineBuilder<TicketState, TicketTrigger> m)
    {
        m.Id(MachineId).Version(1).StartsAt(TicketState.Open, () => new JsonObject());
        m.Start<TicketStartInput>(s =>
            s.Reduce(Set((TicketContext c) => c.Title).FromInput((TicketStartInput i) => i.Title))
                .AnyAuthenticated()
        );
        m.Get(r => r.OwnerOnly());
        m.Watch(r => r.OwnerOnly());
        m.Discard(r => r.OwnerOnly());
        m.In(TicketState.Open)
            .Context<TicketContext>()
            .On(TicketTrigger.Triage)
            .WithInput<TicketTriageInput>()
            .AnyAuthenticated()
            .Reduce(
                Set((TicketContext c) => c.Priority).FromInput((TicketTriageInput i) => i.Priority)
            )
            .To(TicketState.Triaged);
        Closing(m, TicketState.Open);
        Closing(m, TicketState.Triaged);
        m.In(TicketState.Cancelled).Context<TicketContext>();
        m.In(TicketState.Closed).Context<TicketContext>();
    }

    private static void Closing(IMachineBuilder<TicketState, TicketTrigger> m, TicketState from) =>
        m.In(from)
            .Context<TicketContext>()
            .On(TicketTrigger.Cancel)
            .Requires(CancelRole)
            .To(TicketState.Cancelled)
            .On(TicketTrigger.Close)
            .AnyAuthenticated()
            .When(Field((TicketContext c) => c.Title).NonEmpty())
            .To(TicketState.Closed);
}
