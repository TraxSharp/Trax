using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.StateMachine.Persistence.Integration.Fakes;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// The events a caller may send now are worked out on the server, from the instance's state, its guards on the
/// context and the caller's rule for each event, so a client with no copy of the machine can tell what it may do.
/// </summary>
[Property("adr", Adr)]
public class AvailableEventsTests
{
    private const string Adr =
        "Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md";

    private static readonly IMachine Case = new CaseMachine();

    private static readonly IMachineAvailableEvents Events = new MachineAvailableEvents();

    private static JsonObject Titled(string title) => new() { ["title"] = title };

    [Test]
    public async Task A_caller_whose_rule_forbids_cancel_is_not_offered_it()
    {
        var events = await Events.Of(
            Case,
            nameof(CaseState.Open),
            Titled("Leak"),
            DeskRoles.Client("sam")
        );

        events.Should().Equal(nameof(CaseTrigger.Triage), nameof(CaseTrigger.Close));
    }

    [Test]
    public async Task A_caller_who_may_cancel_is_offered_it()
    {
        var events = await Events.Of(
            Case,
            nameof(CaseState.Open),
            Titled("Leak"),
            DeskRoles.Client("kim", CaseMachine.Approver)
        );

        events
            .Should()
            .Equal(
                nameof(CaseTrigger.Triage),
                nameof(CaseTrigger.Cancel),
                nameof(CaseTrigger.Close)
            );
    }

    [Test]
    public async Task A_guard_false_on_the_context_hides_its_event()
    {
        var events = await Events.Of(
            Case,
            nameof(CaseState.Open),
            Titled(""),
            DeskRoles.Client("kim", CaseMachine.Approver)
        );

        events.Should().Equal(nameof(CaseTrigger.Triage), nameof(CaseTrigger.Cancel));
    }

    [Test]
    public async Task A_state_with_no_edge_out_offers_nothing()
    {
        (
            await Events.Of(
                Case,
                nameof(CaseState.Closed),
                Titled("Leak"),
                DeskRoles.Client("kim", CaseMachine.Approver)
            )
        )
            .Should()
            .BeEmpty();
        (
            await Events.Of(
                Case,
                "Unknown",
                Titled("Leak"),
                DeskRoles.Client("kim", CaseMachine.Approver)
            )
        )
            .Should()
            .BeEmpty();
    }

    [Test]
    public async Task An_actor_that_names_no_user_is_offered_nothing()
    {
        var events = await Events.Of(
            Case,
            nameof(CaseState.Open),
            Titled("Leak"),
            DeskRoles.Client(" ", CaseMachine.Approver)
        );

        events.Should().BeEmpty();
    }

    [Test]
    public async Task A_policy_rule_is_evaluated_for_the_caller()
    {
        var desk = new RuledDeskMachine();
        var open = RuledDeskMachine.In(DeskState.Open);

        var admin = await Events.Of(
            desk,
            open.State,
            open.Context,
            DeskRoles.Client("kim", DeskRoles.Admin)
        );
        var plain = await Events.Of(desk, open.State, open.Context, DeskRoles.Client("sam"));

        admin
            .Should()
            .Equal(
                nameof(DeskTrigger.OperatorOrAdmin),
                nameof(DeskTrigger.PolicyOnly),
                nameof(DeskTrigger.Anyone)
            );
        plain.Should().Equal(nameof(DeskTrigger.Anyone));
    }
}
