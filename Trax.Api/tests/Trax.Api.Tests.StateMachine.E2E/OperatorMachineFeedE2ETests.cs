using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Api.GraphQL.Testing;
using Trax.Api.StateMachine.E2E.Fakes;
using Trax.Core.Extensions;
using Trax.Scheduler.Services.Operations;
using Trax.StateMachine.Persistence;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// The operator's live view of state-machine instances over GraphQL: a subscription behind the operations gate that
/// shows each written instance's state, revision and whether it waits on a run, never its context or its owner's
/// key; and one change listener per host, which the dashboard's feed and every GraphQL stream share.
/// <para>Enforces <c>Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md"
)]
[TestFixture]
[NonParallelizable]
public class OperatorMachineFeedE2ETests
{
    private const string Adr =
        "Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md";

    private const string Database = "trax_sm_operator_feed";

    /// <summary>The <c>application_name</c> of the host's database sessions.</summary>
    private const string ApplicationName = "trax_sm_operator_feed_host";

    /// <summary>The <c>application_name</c> of a host's one listening session.</summary>
    private const string ListenerApplicationName = "trax_snapshot_listener";

    private IHost? _host;

    [OneTimeSetUp]
    public async Task Up()
    {
        await E2EHost.RecreateDatabaseAsync(Database);
        _host = await E2EHost.StartAsync(
            Database,
            new CountingCharge(),
            new E2EHostOptions
            {
                Served = [typeof(WizardMachine)],
                ExposeOperations = true,
                ApplicationName = ApplicationName,
            }
        );
    }

    [OneTimeTearDown]
    public async Task Down()
    {
        await ShelfHosts.StopAsync(_host.NotNull());
        await E2EHost.DropDatabaseAsync(Database);
    }

    [Test]
    public async Task The_operator_subscription_is_gated_and_shows_state_revision_and_runs()
    {
        var operatorWs = await GraphQLWs.ConnectAsync(_host.NotNull(), E2EHost.OperatorKey);
        await using var operatorWsDisposal = operatorWs.ConfigureAwait(false);
        await operatorWs.SubscribeAsync("feed", MachineChangedOps.SubscribeOperator());

        // A row written by any path reaches the feed: here one written by hand.
        var first = await WaitUntilListeningAsync(operatorWs);
        first.GetProperty("state").GetString().Should().Be("Naming", "per " + Adr);

        var approving = await _host.NotNull().WizardInApprovingAsync(E2EHost.AliceKey);
        var building = await _host
            .NotNull()
            .AdvanceWizardAsync(E2EHost.AliceKey, "approve", approving.Id);
        JsonElement seen;
        do seen = await NextForAsync(operatorWs, approving.Id);
        while (!MachineResult.SameName(seen.GetProperty("state").GetString(), "Building"));

        seen.GetProperty("revision").GetInt64().Should().Be(building.Revision.NotNull().Value);
        seen.GetProperty("hasLiveInvokedRun")
            .GetBoolean()
            .Should()
            .BeTrue("the operator sees that the instance waits on the run it queued");

        foreach (var caller in new[] { E2EHost.BobKey, null })
        {
            TraxHubSocket ws;
            try
            {
                ws = await GraphQLWs.ConnectAsync(_host.NotNull(), caller);
            }
            catch (Exception ex) when (ex is InvalidOperationException or WebSocketException)
            {
                continue; // refused at the handshake
            }
            await using ((ws).ConfigureAwait(false))
            {
                await ws.SubscribeAsync("feed", MachineChangedOps.SubscribeOperator());
                var answer = await ws.NextAsync("feed");
                answer
                    .GetProperty("type")
                    .GetString()
                    .Should()
                    .Be(
                        "error",
                        $"the feed is behind the operations gate, so {caller ?? "an anonymous caller"} "
                            + "is refused: "
                            + answer.GetRawText()
                    );
            }
        }
    }

    [Test]
    public async Task A_users_draft_change_appears_to_an_operator_without_its_context()
    {
        const string Secret = "Secret-Atlas-7731";
        var operatorWs = await GraphQLWs.ConnectAsync(_host.NotNull(), E2EHost.OperatorKey);
        await using var operatorWsDisposal = operatorWs.ConfigureAwait(false);
        await operatorWs.SubscribeAsync("feed", MachineChangedOps.SubscribeOperator());
        await WaitUntilListeningAsync(operatorWs);
        var raw = new List<string>();
        var operatorSees = Task.Run(async () =>
        {
            // Every event the feed sends until the described draft shows up.
            while (true)
            {
                var data = await operatorWs.NextDataAsync("feed").ConfigureAwait(false);
                raw.Add(data.GetRawText());
                if (
                    MachineResult.SameName(
                        data.GetProperty("onMachineInstanceChanged")
                            .GetProperty("state")
                            .GetString(),
                        nameof(WizardState.Paying)
                    )
                )
                    return;
            }
        });

        var started = await _host.NotNull().StartWizardAsync(E2EHost.AliceKey, title: Secret);
        await _host
            .NotNull()
            .AdvanceWizardAsync(
                E2EHost.AliceKey,
                "describe",
                started.Id,
                WizardOps.DetailsInput(title: Secret, note: "private")
            );
        await operatorSees.WaitAsync(GraphQLWs.DefaultTimeout, TimeProvider.System);

        raw.Should().NotBeEmpty();
        raw.Should()
            .OnlyContain(
                text =>
                    !text.Contains(Secret, StringComparison.Ordinal)
                    && !text.Contains("private", StringComparison.Ordinal)
                    && !text.Contains("alice", StringComparison.OrdinalIgnoreCase),
                "an operator sees that a user's draft changed, never what it holds or whose it is, per "
                    + Adr
            );
    }

    [Test]
    public async Task Each_host_runs_one_listener_shared_by_the_dashboard_and_GraphQL()
    {
        // The dashboard's feed: the shared operations service, read the way the Blazor page reads it.
        var scope = _host.NotNull().Services.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        using var stop = new CancellationTokenSource();
        var dashboard = scope
            .ServiceProvider.GetRequiredService<IOperationsService>()
            .WatchMachineInstancesAsync(WizardMachine.MachineId, stop.Token)
            .GetAsyncEnumerator(stop.Token);
        var dashboardReading = dashboard.MoveNextAsync().AsTask();

        var started = await _host.NotNull().StartWizardAsync(E2EHost.AliceKey);
        var userWs = await GraphQLWs.ConnectAsync(
            _host.NotNull(),
            E2EHost.AliceKey,
            cancellationToken: CancellationToken.None
        );
        await using var userWsDisposal = userWs.ConfigureAwait(false);
        await userWs.SubscribeAsync("mine", MachineChangedOps.Subscribe(started.Id));
        await userWs.NextChangeAsync("mine");
        var operatorWs = await GraphQLWs.ConnectAsync(
            _host.NotNull(),
            E2EHost.OperatorKey,
            cancellationToken: CancellationToken.None
        );
        await using var operatorWsDisposal = operatorWs.ConfigureAwait(false);
        await operatorWs.SubscribeAsync("feed", MachineChangedOps.SubscribeOperator());
        await WaitUntilListeningAsync(operatorWs);
        await _host
            .NotNull()
            .AdvanceWizardAsync(E2EHost.AliceKey, "describe", started.Id, WizardOps.DetailsInput());
        await NextForAsync(operatorWs, started.Id);
        (
            await dashboardReading.WaitAsync(
                GraphQLWs.DefaultTimeout,
                TimeProvider.System,
                cancellationToken: CancellationToken.None
            )
        )
            .Should()
            .BeTrue("the dashboard's feed heard the write too");

        // The listener's session names itself, whatever the host's own sessions are called.
        await AssertOneListenerSessionAsync();

        await stop.CancelAsync();
        try
        {
            await dashboard.DisposeAsync();
        }
        catch (OperationCanceledException) { }
    }

    [Test]
    public async Task After_a_listener_reconnect_the_operator_feed_sends_a_reload()
    {
        var operatorWs = await GraphQLWs.ConnectAsync(_host.NotNull(), E2EHost.OperatorKey);
        await using var operatorWsDisposal = operatorWs.ConfigureAwait(false);
        await operatorWs.SubscribeAsync(
            "feed",
            $"subscription {{ onMachineInstanceChanged(machine: {WizardOps.Literal(WizardMachine.MachineId)}) {{ {MachineChangedOps.OperatorFields} reload }} }}"
        );
        await WaitUntilListeningAsync(operatorWs);

        // The listener's session is cut: whatever is written until it listens again is never announced.
        await E2ESql.ExecuteAsync(
            Database,
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE application_name = @name "
                + "AND datname = current_database()",
            ("name", ListenerApplicationName)
        );

        // After the listener reconnects, writes made meanwhile were never announced, so the operator is told to read
        // the instances again, per the ADR: the wait ends at the reload, and NextDataAsync fails the test when none
        // arrives within its timeout.
        JsonElement change;
        do change = (await operatorWs.NextDataAsync("feed")).GetProperty(
            "onMachineInstanceChanged"
        );
        while (!change.GetProperty("reload").GetBoolean());
    }

    [Test]
    public async Task An_instance_whose_timer_is_due_while_no_poller_fires_it_is_overdue_and_counted_stuck()
    {
        var approving = await _host.NotNull().WizardInApprovingAsync(E2EHost.AliceKey);
        var poller = _host.NotNull().Services.GetRequiredService<InvokeOutcomeReconciler>();
        await poller.StopAsync(CancellationToken.None);
        try
        {
            await E2ESql.ExecuteAsync(
                Database,
                "UPDATE trax.snapshot_draft SET due_at = now() - interval '1 hour' "
                    + "WHERE machine = @machine AND id = @id",
                ("machine", WizardMachine.MachineId),
                ("id", approving.Id)
            );

            using var doc = await _host
                .NotNull()
                .PostAsync(
                    $$"""
                    { operations {
                        machineInstances(machine: "{{WizardMachine.MachineId}}", stuck: true, take: 500) {
                          items { id state dueAt overdue stuck inStateSince updatedAt waitingOn { executionId trainState } }
                        }
                        machineInstanceCounts(machine: "{{WizardMachine.MachineId}}") { state ownerKind count stuck }
                    } }
                    """,
                    apiKey: E2EHost.OperatorKey
                );
            doc.RootElement.TryGetProperty("errors", out _)
                .Should()
                .BeFalse(doc.RootElement.GetRawText());
            var operations = doc.RootElement.GetProperty("data").GetProperty("operations");

            await AssertOverdueItemAsync(operations, approving.Id).ConfigureAwait(false);
            AssertCountedStuck(operations);
        }
        finally
        {
            await E2ESql
                .ExecuteAsync(
                    Database,
                    "DELETE FROM trax.snapshot_draft WHERE machine = @machine AND id = @id",
                    ("machine", WizardMachine.MachineId),
                    ("id", approving.Id)
                )
                .ConfigureAwait(false);
            await poller.StartAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task AssertOneListenerSessionAsync()
    {
        var listeners = await E2ESql
            .ScalarAsync<long>(
                Database,
                "SELECT count(*) FROM pg_stat_activity WHERE application_name = @name "
                    + "AND datname = current_database()",
                ("name", ListenerApplicationName)
            )
            .ConfigureAwait(false);
        listeners
            .Should()
            .Be(
                1,
                "one listening session serves every subscriber on a host, the dashboard's and GraphQL's, per "
                    + Adr
            );
    }

    private static async Task AssertOverdueItemAsync(JsonElement operations, Guid id)
    {
        var item = operations
            .GetProperty("machineInstances")
            .GetProperty("items")
            .EnumerateArray()
            .Single(i =>
                string.Equals(
                    i.GetProperty("id").GetString(),
                    id.ToString(),
                    StringComparison.Ordinal
                )
            );
        item.GetProperty("state").GetString().Should().Be(nameof(WizardState.Approving));
        item.GetProperty("dueAt").ValueKind.Should().Be(JsonValueKind.String);
        item.GetProperty("overdue")
            .GetBoolean()
            .Should()
            .BeTrue("its timer is an hour past due and nothing fired it");
        item.GetProperty("stuck").GetBoolean().Should().BeTrue();
        item.GetProperty("waitingOn").ValueKind.Should().Be(JsonValueKind.Null);
        var entered = await E2ESql
            .ScalarAsync<DateTime>(
                Database,
                "SELECT t.occurred_at FROM trax.snapshot_transition t "
                    + "JOIN trax.snapshot_draft d ON d.row_id = t.draft_row_id "
                    + "WHERE d.machine = @machine AND d.id = @id AND t.to_state = @state "
                    + "AND t.from_state IS DISTINCT FROM t.to_state "
                    + "ORDER BY t.occurred_at DESC LIMIT 1",
                ("machine", WizardMachine.MachineId),
                ("id", id),
                ("state", nameof(WizardState.Approving))
            )
            .ConfigureAwait(false);
        entered.Should().NotBe(default, "the store records the transition into Approving");
        DateTimeOffset
            .Parse(
                item.GetProperty("inStateSince").GetString().NotNull(),
                CultureInfo.InvariantCulture
            )
            .UtcDateTime.Should()
            .BeCloseTo(
                entered,
                TimeSpan.FromMilliseconds(1),
                "it is the recorded transition into its state"
            );
    }

    private static void AssertCountedStuck(JsonElement operations)
    {
        operations
            .GetProperty("machineInstanceCounts")
            .EnumerateArray()
            .Single(c =>
                string.Equals(
                    c.GetProperty("state").GetString(),
                    nameof(WizardState.Approving),
                    StringComparison.Ordinal
                )
                && string.Equals(
                    c.GetProperty("ownerKind").GetString(),
                    "USER",
                    StringComparison.Ordinal
                )
            )
            .GetProperty("stuck")
            .GetInt64()
            .Should()
            .BeGreaterThanOrEqualTo(1, "the overdue instance is counted stuck in its state");
    }

    // graphql-transport-ws sends no ack for subscribe, so the feed is live only once a write reaches it, and a write
    // made before the server registered the subscription is never announced to it. Writes a system draft by hand
    // until one is seen, and returns the event about it.
    private static async Task<JsonElement> WaitUntilListeningAsync(TraxHubSocket ws)
    {
        using var deadline = new CancellationTokenSource(GraphQLWs.DefaultTimeout);
        while (true)
        {
            deadline.IsCancellationRequested.Should().BeFalse("a written draft reaches the feed");
            var probe = Guid.NewGuid();
            await E2ESql
                .ExecuteAsync(
                    Database,
                    "INSERT INTO trax.snapshot_draft (id, user_key, machine, version, state, context, "
                        + "concurrency_token, updated_at, created_at, owner_kind) "
                        + "VALUES (@id, NULL, @machine, 1, 'Naming', '{}'::jsonb, gen_random_uuid(), now(), now(), "
                        + "'system')",
                    ("id", probe),
                    ("machine", WizardMachine.MachineId)
                )
                .ConfigureAwait(false);
            if (
                await SeenWithinAsync(ws, probe, TimeSpan.FromSeconds(1)).ConfigureAwait(false) is
                { } seen
            )
                return seen;
        }
    }

    // The operator event about instance `id` if one arrives within `window`, skipping events about others.
    private static async Task<JsonElement?> SeenWithinAsync(
        TraxHubSocket ws,
        Guid id,
        TimeSpan window
    )
    {
        var clock = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(clock) < window)
        {
            var message = await ws.TryNextAsync(
                    "feed",
                    window - TimeProvider.System.GetElapsedTime(clock)
                )
                .ConfigureAwait(false);
            if (message is null)
                return null;
            var change = message
                .Value.GetProperty("payload")
                .GetProperty("data")
                .GetProperty("onMachineInstanceChanged");
            if (
                string.Equals(
                    change.GetProperty("id").GetString(),
                    id.ToString(),
                    StringComparison.Ordinal
                )
            )
                return change;
        }
        return null;
    }

    // The next operator event about instance `id`, skipping events about others.
    private static async Task<JsonElement> NextForAsync(TraxHubSocket ws, Guid id)
    {
        while (true)
        {
            var change = (await ws.NextDataAsync("feed").ConfigureAwait(false)).GetProperty(
                "onMachineInstanceChanged"
            );
            if (
                string.Equals(
                    change.GetProperty("id").GetString(),
                    id.ToString(),
                    StringComparison.Ordinal
                )
            )
                return change;
        }
    }
}
