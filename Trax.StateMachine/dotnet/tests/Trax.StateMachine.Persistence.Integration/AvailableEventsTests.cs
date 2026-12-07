using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.StateMachine.Persistence.Integration.Fakes;
using Trax.StateMachine.Persistence.Integration.Fixtures;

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

    private static readonly IMachineAvailableEvents Events = ById(Case);

    private static JsonObject Titled(string title) => new() { ["title"] = title };

    private static string NewUser() => $"user-{Guid.NewGuid():N}";

    // The events service over a registry that serves exactly the given machines from the test database.
    private static MachineAvailableEvents ById(params IMachine[] machines)
    {
        var services = new ServiceCollection();
        services.AddScoped<ISnapshotMachineRegistry>(_ =>
        {
            var context = TestDb.NewContext();
            return new SnapshotMachineRegistry(
                machines,
                TestDb.NewStore(context),
                TestDb.NewClaims(context),
                new IdempotentEffect(TestDb.NewClaims(context)),
                new ServiceCollection().BuildServiceProvider()
            );
        });
        return new MachineAvailableEvents(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>()
        );
    }

    private static async Task<Guid> Seed(
        string user,
        IMachine machine,
        string state,
        JsonObject context
    )
    {
        var id = Guid.NewGuid();
        (
            await TestDb
                .NewStore()
                .Upsert(
                    user,
                    id,
                    new Snapshot
                    {
                        Machine = machine.Name,
                        Version = 1,
                        State = state,
                        Context = context,
                    }
                )
                .ConfigureAwait(false)
        ).Should().BeTrue();
        return id;
    }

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

    [Test]
    public async Task An_instance_id_alone_answers_as_its_state_and_context_do()
    {
        var owner = NewUser();
        var caller = DeskRoles.Client(owner, CaseMachine.Approver);
        var id = await Seed(owner, Case, nameof(CaseState.Open), Titled("Leak"));

        var byId = await Events.Of(Case, id, caller);
        var byState = await Events.Of(Case, nameof(CaseState.Open), Titled("Leak"), caller);

        byId.Should().NotBeNull().And.Equal(byState);
        byState
            .Should()
            .Equal(
                nameof(CaseTrigger.Triage),
                nameof(CaseTrigger.Cancel),
                nameof(CaseTrigger.Close)
            );
    }

    [Test]
    public async Task A_caller_the_get_rule_refuses_is_answered_as_an_unknown_id_is()
    {
        var viewer = new ViewerReadMachine();
        var events = ById(viewer);
        var owner = NewUser();
        var id = await Seed(owner, viewer, nameof(TurnstileState.Locked), new JsonObject());

        var refused = await events.Of(viewer, id, DeskRoles.Client(owner));
        var unknown = await events.Of(
            viewer,
            Guid.NewGuid(),
            DeskRoles.Client(owner, ViewerReadMachine.Viewer)
        );
        var read = await events.Of(viewer, id, DeskRoles.Client(owner, ViewerReadMachine.Viewer));

        refused
            .Should()
            .BeNull($"get reads nothing for an owner without the role its rule names. See {Adr}");
        unknown.Should().BeNull($"get answers an unknown id with no instance. See {Adr}");
        read.NotNull().Should().Equal(nameof(TurnstileTrigger.Coin));
    }

    [Test]
    public async Task Another_users_instance_is_answered_as_an_unknown_id_is()
    {
        var owner = NewUser();
        var id = await Seed(owner, Case, nameof(CaseState.Open), Titled("Leak"));

        var events = await Events.Of(Case, id, DeskRoles.Client(NewUser(), CaseMachine.Approver));

        events.Should().BeNull($"get reads only the caller's own instances. See {Adr}");
    }

    [Test]
    public async Task A_stored_instance_the_machine_cannot_read_offers_nothing()
    {
        var owner = NewUser();
        // A state the machine does not declare: the draft service reads the row, and cannot rehydrate it.
        var id = await Seed(owner, Case, "NoSuchState", Titled("Leak"));

        var events = await Events.Of(Case, id, DeskRoles.Client(owner, CaseMachine.Approver));

        events
            .Should()
            .NotBeNull("the instance is there, and the caller may read it")
            .And.BeEmpty("nothing can be sent to an instance the machine cannot read");
    }

    [Test]
    public async Task A_machine_the_registry_does_not_serve_is_answered_as_an_unknown_id_is()
    {
        var owner = NewUser();
        var id = await Seed(owner, Case, nameof(CaseState.Open), Titled("Leak"));

        var events = await ById().Of(Case, id, DeskRoles.Client(owner, CaseMachine.Approver));

        events
            .Should()
            .BeNull($"a machine the host does not serve has no instance to read. See {Adr}");
    }
}
