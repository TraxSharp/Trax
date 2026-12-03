using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Core.Decisions;
using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.Effect.Services.ServiceTrain;
using Trax.StateMachine.Features;
using Trax.StateMachine.Persistence.Decisions;
using Trax.StateMachine.Persistence.FromIr;
using Trax.StateMachine.Persistence.Integration.Fakes;
using Trax.StateMachine.Persistence.Integration.Fixtures;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// A machine served from its IR file and its host entry, with no C# class, is served by the host as any other machine
/// is (ADR <c>Trax.Docs/adr/0058</c>): the host's startup checks find every rule they ask for, the draft service starts
/// and advances it under the host entry's rules, and a state that invokes a train launches it and takes its outcome.
/// </summary>
[TestFixture(StoreProvider.Postgres)]
[TestFixture(StoreProvider.Sqlite)]
public class IrMachineHostTests(StoreProvider provider)
{
    private const string Rider = "Rider";

    private InstanceHost? _host;
    private RecordingLauncher? _launcher;
    private IMachine? _turnstile;
    private IMachine? _ingest;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        // Renamed, so they do not collide with the hand-written machines the host's scan registers.
        var turnstile = await Ir("turnstile", "ir-turnstile").ConfigureAwait(false);
        var ingest = await Ir("ingest", "ir-ingest").ConfigureAwait(false);
        var riders = new AccessRule([
            [Rider],
        ]);
        var anyone = new TriggerAccess(AccessRule.AnyAuthenticated);
        var machines = IrMachines.Create(
            [
                new IrMachines.Source(
                    turnstile,
                    Host(turnstile) with
                    {
                        Start = riders,
                        Read = riders,
                        Triggers = new Dictionary<string, TriggerAccess>(StringComparer.Ordinal)
                        {
                            ["Coin"] = new(riders),
                            ["Push"] = anyone,
                        },
                    }
                ),
                new IrMachines.Source(
                    ingest,
                    Host(ingest) with
                    {
                        Start = AccessRule.AnyAuthenticated,
                        Read = AccessRule.AnyAuthenticated,
                        Triggers = new Dictionary<string, TriggerAccess>(StringComparer.Ordinal)
                        {
                            ["Start"] = anyone,
                            ["Retry"] = anyone,
                            ["Abandon"] = anyone,
                            ["Approve"] = anyone,
                        },
                        Invokes = new Dictionary<string, HostInvoke>(StringComparer.Ordinal)
                        {
                            ["Fetching"] = new(
                                "Fetching",
                                typeof(IFetchFromIrTrain).FullName.NotNull(),
                                new Dictionary<string, string>(StringComparer.Ordinal)
                                {
                                    ["source"] = "source",
                                }
                            ),
                        },
                    }
                ),
            ],
            [typeof(IFetchFromIrTrain).Assembly]
        );
        (_turnstile, _ingest) = (machines[0], machines[1]);
        _launcher = new RecordingLauncher();
        _host = InstanceHost.Create(
            provider,
            launcher: _launcher.NotNull(),
            services: s => s.AddIrMachines(machines)
        );
    }

    [OneTimeTearDown]
    public void TearDown() => _host?.Dispose();

    private static string NewUser() => $"rider-{Guid.NewGuid():N}";

    [Test]
    public async Task The_hosts_startup_checks_find_every_rule_they_ask_for()
    {
        var problems = await MachineRulesStartupValidator.Problems(
            [_turnstile.NotNull(), _ingest.NotNull()],
            new StateMachineOptions(),
            caller: null
        );

        problems
            .Should()
            .BeEmpty("the host entry gives every client event, start, read and discard its rule");
    }

    [Test]
    public async Task A_machine_with_no_read_rule_is_refused_at_startup()
    {
        var ir = await Ir("turnstile", "ir-turnstile-unread").ConfigureAwait(false);
        var unread = IrMachines.Create(
            new IrMachines.Source(
                ir,
                Host(ir) with
                {
                    Start = AccessRule.AnyAuthenticated,
                    Triggers = new Dictionary<string, TriggerAccess>(StringComparer.Ordinal)
                    {
                        ["Coin"] = new(AccessRule.AnyAuthenticated),
                        ["Push"] = new(AccessRule.AnyAuthenticated),
                    },
                }
            ),
            []
        );

        var problems = await MachineRulesStartupValidator
            .Problems([unread], new StateMachineOptions(), caller: null)
            .ConfigureAwait(false);

        problems.Should().ContainSingle().Which.Should().Contain("get, changed, discard");
    }

    [Test]
    public async Task A_client_is_held_to_the_host_entrys_rules()
    {
        var user = NewUser();
        using var scope = _host.NotNull().Scope();
        var service = _host.NotNull().Service(scope, "ir-turnstile");

        (await service.Start(DeskRoles.Client(user), new JsonObject(), requestId: "s0"))
            .Should()
            .BeOfType<StartOutcome.Rejected>()
            .Which.Code.Should()
            .Be(RefusalCode.Forbidden, "only a rider may start one");

        var started = (
            await service.Start(DeskRoles.Client(user, Rider), new JsonObject(), requestId: "s1")
        )
            .Should()
            .BeOfType<StartOutcome.Started>()
            .Subject;
        var id = started.Id;

        (
            await service.Advance(
                DeskRoles.Client(user),
                id,
                "Coin",
                new JsonObject { ["coin"] = "quarter" },
                requestId: "a1"
            )
        )
            .Should()
            .BeOfType<AdvanceOutcome.Rejected>()
            .Which.Reason.Should()
            .Be(RefusalCode.Forbidden, "Coin requires a rider");

        (
            await service.Advance(
                DeskRoles.Client(user, Rider),
                id,
                "Coin",
                new JsonObject { ["coin"] = "quarter" },
                requestId: "a2"
            )
        )
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>()
            .Which.Snapshot.State.Should()
            .Be("Unlocked");

        (await service.Advance(DeskRoles.Client(user), id, "Push", requestId: "a3"))
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>("Push admits any signed-in caller")
            .Which.Snapshot.State.Should()
            .Be("Locked");
    }

    [Test]
    public async Task An_invoking_state_runs_the_named_train_and_takes_its_outcome()
    {
        var user = NewUser();
        Guid id;
        using (var scope = _host.NotNull().Scope())
        {
            var service = _host.NotNull().Service(scope, "ir-ingest");
            id = (await service.Start(DeskRoles.Client(user), new JsonObject(), requestId: "s1"))
                .Should()
                .BeOfType<StartOutcome.Started>()
                .Subject.Id;
            (await service.Advance(DeskRoles.Client(user), id, "Start", requestId: "a1"))
                .Should()
                .BeOfType<AdvanceOutcome.Advanced>()
                .Which.Snapshot.State.Should()
                .Be("Fetching");
        }

        var launch = _launcher
            .NotNull()
            .Launches.Should()
            .ContainSingle(l => l.InvokedBy.InstanceId == id)
            .Subject;
        launch.TrainType.Should().Be(typeof(IFetchFromIrTrain));
        launch
            .Input.Should()
            .Be(new FetchFromIrInput("s3://bucket/partition-1"), "the host entry maps source");

        var token = (await _host.NotNull().Rows(id)).Single().InvokeToken.NotNull();
        using (var scope = _host.NotNull().Scope())
            await scope
                .ServiceProvider.GetRequiredService<IDataContext>()
                .WorkQueues.Where(w => w.ExternalId == token)
                .ExecuteUpdateAsync(s => s.SetProperty(w => w.Status, WorkQueueStatus.Cancelled));
        using (var scope = _host.NotNull().Scope())
            (await scope.ServiceProvider.GetRequiredService<IInvokedRunOutcomes>().Deliver(token))
                .Should()
                .Be("Cancelled", "the cancelled outcome's edge goes where the IR says");
    }

    [Test]
    public async Task A_state_that_decides_queues_the_library_train_with_the_judged_field_alone()
    {
        var dir = await TicketMachines.Write();
        try
        {
            var launcher = new RecordingLauncher();
            using var host = InstanceHost.Create(
                provider,
                launcher: launcher,
                options: o => o.ServeFeatures(dir),
                services: s => s.AddKeyedSingleton<IDecider>("default", new ScriptedDecider())
            );
            var user = NewUser();
            var id = await SendTicket(host, user, "I want my money back");

            var launch = launcher
                .Launches.Should()
                .ContainSingle(l => l.InvokedBy.InstanceId == id)
                .Subject;
            launch.TrainType.Should().Be(typeof(IDecideTrain));
            launch
                .Input.Should()
                .Be(
                    new DecisionAsking(
                        "ticket",
                        "Triaging",
                        "ticket-route",
                        "I want my money back"
                    ),
                    "the server names the decision, and the decider is given the judged field and nothing else"
                );
            launch.StarterHash.Should().NotBeNull("the run is counted against the ticket's owner");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task A_host_with_no_decider_for_a_decisions_key_is_refused_at_startup()
    {
        var dir = await TicketMachines.Write();
        try
        {
            using var host = InstanceHost.Create(
                provider,
                launcher: new RecordingLauncher(),
                options: o => o.ServeFeatures(dir),
                services: s => s.AddKeyedSingleton<IDecider>("other", new ScriptedDecider())
            );

            var check = host
                .Services.GetServices<IHostedService>()
                .OfType<DecidersStartupValidator>()
                .Should()
                .ContainSingle()
                .Subject;
            var act = () => check.StartingAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<InvalidOperationException>()
                .WithMessage("*'default' answers 'ticket-route'*no IDecider is registered*");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task A_host_with_the_decider_for_every_key_starts()
    {
        var dir = await TicketMachines.Write();
        try
        {
            using var host = InstanceHost.Create(
                provider,
                launcher: new RecordingLauncher(),
                options: o => o.ServeFeatures(dir),
                services: s => s.AddKeyedSingleton<IDecider>("default", new ScriptedDecider())
            );

            var check = host
                .Services.GetServices<IHostedService>()
                .OfType<DecidersStartupValidator>()
                .Single();
            await check.StartingAsync(CancellationToken.None);
            using var scope = host.Scope();
            scope
                .ServiceProvider.GetService<IDecideTrain>()
                .Should()
                .NotBeNull("the host serves a decision, so it runs the train that asks it");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void A_host_that_serves_no_decision_registers_neither_the_train_nor_its_check()
    {
        using var scope = _host.NotNull().Scope();

        scope.ServiceProvider.GetService<IDecideTrain>().Should().BeNull();
        _host
            .NotNull()
            .Services.GetServices<IHostedService>()
            .OfType<DecidersStartupValidator>()
            .Should()
            .BeEmpty("a host whose machines decide nothing starts as it did before");
    }

    // Starts user's ticket and sends message on it, which enters Triaging; answers the ticket's id.
    internal static async Task<Guid> SendTicket(InstanceHost host, string user, string message)
    {
        using var scope = host.Scope();
        var service = host.Service(scope, "ticket");
        var id = (
            await service
                .Start(
                    DeskRoles.Client(user),
                    new JsonObject(),
                    requestId: Guid.NewGuid().ToString("N")
                )
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<StartOutcome.Started>()
            .Subject.Id;
        (
            await service
                .Advance(
                    DeskRoles.Client(user),
                    id,
                    "Send",
                    new JsonObject { ["message"] = message },
                    requestId: Guid.NewGuid().ToString("N")
                )
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>()
            .Which.Snapshot.State.Should()
            .Be("Triaging");
        return id;
    }

    private static async Task<JsonObject> Ir(string name, string id)
    {
        var ir = JsonNode
            .Parse(await File.ReadAllTextAsync(IrFile(name)).ConfigureAwait(false))
            .NotNull()
            .AsObject();
        ir["id"] = id;
        return ir;
    }

    private static string IrFile(string name)
    {
        for (
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            dir is not null;
            dir = dir.Parent
        )
        {
            var file = Path.Combine(
                dir.FullName,
                "conformance",
                "machines",
                name,
                $"{name}.ir.json"
            );
            if (File.Exists(file))
                return file;
        }
        throw new FileNotFoundException($"conformance/machines/{name}/{name}.ir.json");
    }

    private static HostMachine Host(JsonObject ir) =>
        new(
            ir["id"].NotNull().GetValue<string>(),
            Convert.ToHexStringLower(
                SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson.Serialize(ir)))
            ),
            SystemKey: null,
            Start: null,
            Read: null,
            new Dictionary<string, TriggerAccess>(StringComparer.Ordinal),
            new Dictionary<string, HostInvoke>(StringComparer.Ordinal)
        );
}
