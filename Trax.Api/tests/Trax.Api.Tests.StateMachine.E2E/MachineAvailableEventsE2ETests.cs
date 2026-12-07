using System.Text.Json;
using AwesomeAssertions;
using HotChocolate.Execution;
using HotChocolate.Types;
using Microsoft.Extensions.Hosting;
using Trax.Api.StateMachine.E2E.Fakes;
using Trax.Core.Extensions;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// Every machine answer says which events its caller may send now, <c>availableEvents</c>, spelled as the event's
/// field under the machine: worked out on the server from the instance's state, its guards on the context and the
/// caller's own rule for each event, so a client with no copy of the machine knows what it may do. <c>get</c>, each
/// event's answer and the push (computed for each subscriber) all carry it.
/// <para>Enforces <c>Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md"
)]
[TestFixture]
[NonParallelizable]
public class MachineAvailableEventsE2ETests
{
    private const string Database = "trax_sm_machine_available_events";

    private IHost? _host;
    private IRequestExecutor? _executor;

    [OneTimeSetUp]
    public async Task Up()
    {
        await E2EHost.RecreateDatabaseAsync(Database);
        _host = await E2EHost.StartAsync(
            Database,
            new CountingCharge(),
            new E2EHostOptions { Served = [typeof(TicketMachine)] }
        );
        _executor = await _host.NotNull().ExecutorAsync();
    }

    [OneTimeTearDown]
    public async Task Down()
    {
        _host?.Dispose();
        await E2EHost.DropDatabaseAsync(Database);
    }

    [Test]
    public void The_answer_and_the_push_both_carry_availableEvents()
    {
        var schema = _executor.NotNull().Schema;

        ((ObjectType)schema.Types["TicketMachineResult"])
            .Fields["availableEvents"]
            .Type.Print()
            .Should()
            .Be("[String!]!");
        ((ObjectType)schema.Types["TicketMachineChange"])
            .Fields["availableEvents"]
            .Type.Print()
            .Should()
            .Be("[String!]!");
    }

    [Test]
    public async Task Get_leaves_out_an_event_the_callers_rule_forbids()
    {
        var bobs = await StartAsync(E2EHost.BobKey, "Leak");
        var alices = await StartAsync(E2EHost.AliceKey, "Leak");

        (await GetAsync(E2EHost.BobKey, bobs))
            .Should()
            .Equal(["triage", "close"], "Bob's key does not carry the role Cancel requires");
        (await GetAsync(E2EHost.AliceKey, alices))
            .Should()
            .Equal(["triage", "cancel", "close"], "Alice may cancel");
    }

    [Test]
    public async Task Get_leaves_out_an_event_whose_guard_is_false_on_the_context()
    {
        var untitled = await StartAsync(E2EHost.AliceKey, "");

        (await GetAsync(E2EHost.AliceKey, untitled))
            .Should()
            .Equal(["triage", "cancel"], "Close is guarded on the title not being empty");
    }

    [Test]
    public async Task An_events_answer_carries_what_its_caller_may_send_from_the_new_state()
    {
        var bobs = await StartAsync(E2EHost.BobKey, "Leak");
        var alices = await StartAsync(E2EHost.AliceKey, "Leak");

        (await TriageAsync(E2EHost.BobKey, bobs)).Should().Equal(["close"]);
        (await TriageAsync(E2EHost.AliceKey, alices)).Should().Equal(["cancel", "close"]);
    }

    [Test]
    public async Task A_refused_answer_offers_nothing()
    {
        var bobs = await StartAsync(E2EHost.BobKey, "Leak");

        using var doc = await _host
            .NotNull()
            .PostAsync(
                $"mutation {{ machines {{ ticket {{ cancel(id: {Literal(bobs)}, requestId: {Literal(WizardOps.NewRequestId())}) {{ availableEvents problem {{ code }} }} }} }} }}",
                apiKey: E2EHost.BobKey
            );
        var answer = Ticket(doc, "cancel");

        answer.GetProperty("problem").GetProperty("code").GetString().Should().Be("FORBIDDEN");
        Events(answer).Should().BeEmpty();
    }

    [Test]
    public async Task Each_subscriber_is_pushed_what_its_own_rules_allow()
    {
        var bobs = await StartAsync(E2EHost.BobKey, "Leak");
        var alices = await StartAsync(E2EHost.AliceKey, "Leak");
        await using var bob = await GraphQLWs.ConnectAsync(_host.NotNull(), E2EHost.BobKey);
        await using var alice = await GraphQLWs.ConnectAsync(_host.NotNull(), E2EHost.AliceKey);
        await bob.SubscribeAsync("1", Subscribe(bobs));
        await alice.SubscribeAsync("1", Subscribe(alices));

        Events(Changed(await bob.NextDataAsync("1"))).Should().Equal(["triage", "close"]);
        Events(Changed(await alice.NextDataAsync("1")))
            .Should()
            .Equal(["triage", "cancel", "close"]);

        await TriageAsync(E2EHost.BobKey, bobs);
        await TriageAsync(E2EHost.AliceKey, alices);

        Events(Changed(await bob.NextDataAsync("1"))).Should().Equal(["close"]);
        Events(Changed(await alice.NextDataAsync("1"))).Should().Equal(["cancel", "close"]);
    }

    private async Task<Guid> StartAsync(string apiKey, string title)
    {
        using var doc = await _host
            .NotNull()
            .PostAsync(
                $"mutation {{ machines {{ ticket {{ start(input: {{ title: {Literal(title)} }}, requestId: {Literal(WizardOps.NewRequestId())}) {{ id problem {{ code }} }} }} }} }}",
                apiKey: apiKey
            )
            .ConfigureAwait(false);
        return Ticket(doc, "start").GetProperty("id").GetGuid();
    }

    private async Task<IReadOnlyList<string>> GetAsync(string apiKey, Guid id)
    {
        using var doc = await _host
            .NotNull()
            .PostAsync(
                $"query {{ machines {{ ticket {{ get(id: {Literal(id)}) {{ state availableEvents }} }} }} }}",
                apiKey: apiKey
            )
            .ConfigureAwait(false);
        return Events(Ticket(doc, "get"));
    }

    private async Task<IReadOnlyList<string>> TriageAsync(string apiKey, Guid id)
    {
        using var doc = await _host
            .NotNull()
            .PostAsync(
                $"mutation {{ machines {{ ticket {{ triage(id: {Literal(id)}, input: {{ priority: Low }}, requestId: {Literal(WizardOps.NewRequestId())}) {{ state availableEvents problem {{ code }} }} }} }} }}",
                apiKey: apiKey
            )
            .ConfigureAwait(false);
        var answer = Ticket(doc, "triage");
        answer.GetProperty("problem").ValueKind.Should().Be(JsonValueKind.Null);
        return Events(answer);
    }

    private static string Subscribe(Guid id) =>
        $"subscription {{ ticketChanged(id: {Literal(id)}) {{ state availableEvents }} }}";

    private static JsonElement Changed(JsonElement data) =>
        data.GetProperty("ticketChanged").Clone();

    private static IReadOnlyList<string> Events(JsonElement answer) =>
        answer
            .GetProperty("availableEvents")
            .EnumerateArray()
            .Select(e => e.GetString().NotNull())
            .ToList();

    private static string Literal(Guid id) => WizardOps.Literal(id.ToString());

    private static string Literal(string value) => WizardOps.Literal(value);

    private static JsonElement Ticket(JsonDocument doc, string field)
    {
        WizardOps.FailOnErrors(doc, field);
        return doc
            .RootElement.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("ticket")
            .GetProperty(field)
            .Clone();
    }
}
