using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Audit;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Api.Tests.Stress.Fixtures;
using Trax.Api.Tests.Stress.Utils;
using Trax.Core.Extensions;
using Trax.Effect.Attributes;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrainExecution;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Services.JobSubmitter;
using Trax.Scheduler.Services.Operations;
using Trax.Scheduler.Services.TraxScheduler;
using Trax.StateMachine;
using Trax.StateMachine.Persistence;
using Trax.StateMachine.Persistence.Mutations;
using static Trax.StateMachine.Rules;
using OperationResult = HotChocolate.Execution.OperationResult;

namespace Trax.Api.Tests.Stress.IntegrationTests;

/// <summary>
/// What one typed machine event costs: one run recorded for the internal advance train, one audit entry, and one
/// change notice on <c>trax_snapshot_changed</c>, each counted over a few hundred events, with the time per event
/// bounded. Runs on its own host over the stress database; it seeds nothing, because an event's cost is per row.
/// <para>Enforces <c>Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md"
)]
[TestFixture]
[Category("Stress")]
[Explicit("Stress suite. Run with dotnet test --filter TestCategory=Stress")]
public class MachineEventStressTests
{
    private const string Adr =
        "Trax.Docs/adr/0048-a-machine-is-served-as-a-typed-api-and-the-server-applies-every-transition.md";

    /// <summary>The change feed's channel; a notice carries only the row id.</summary>
    private const string Channel = "trax_snapshot_changed";

    private const int Events = 200;

    /// <summary>The mean an event may take through the whole pipeline, write and notice included.</summary>
    private static readonly TimeSpan PerEventBudget = TimeSpan.FromMilliseconds(40);

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("TRAX_STRESS_CONNECTION")
        ?? string.Create(
            CultureInfo.InvariantCulture,
            $"Host=localhost;Port={TestPostgres.Port};Database=trax_api_stress;Username=trax;Password=trax123;"
        ) + "Maximum Pool Size=16;Timeout=30;Command Timeout=1200;Include Error Detail=true";

    private IHost? _host;
    private IRequestExecutor? _executor;

    [OneTimeSetUp]
    public async Task Up()
    {
        BulkSeeder.EnsureDatabaseExists(ConnectionString);
        _host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddLogging(x => x.SetMinimumLevel(LogLevel.Warning));
                services.AddAuthorization();
                services.AddTrax(trax =>
                    trax.AddEffects(effects =>
                            effects
                                .SetEffectLogLevel(LogLevel.Warning)
                                .UsePostgres(ConnectionString)
                                .AddJson()
                        )
                        .AddStateMachines(typeof(StressToggleMachine).Assembly)
                        .AddMediator(typeof(StressToggleMachine).Assembly)
                );
                services.AddSingleton<ISnapshotPrincipal>(new FixedPrincipal());
                services.AddTraxApi();
                // The machine trains authorize the request's HTTP user, which an in-process executor has none of.
                services.AddSingleton<IHttpContextAccessor>(
                    new MachineChangedStressTests.FixedHttpContext()
                );
                // The operations queries keep the root query non-empty until the machines root exists.
                services.AddScoped<IOperationsService>(sp => new OperationsService(
                    sp.GetRequiredService<ITrainDiscoveryService>(),
                    sp.GetRequiredService<IDataContextProviderFactory>(),
                    new SchedulerConfiguration(),
                    sp.GetRequiredService<ITrainExecutionService>()
                ));
                services.AddScoped(_ => MachineChangedStressTests.Unused<IJobSubmitter>.Create());
                services.AddScoped(_ => MachineChangedStressTests.Unused<ITraxScheduler>.Create());
                services.AddTraxGraphQL(graphql =>
                    graphql
                        .ExposeOperationQueries()
                        .AllowAnonymousOperations()
                        .AddAudit<CountingAuditSink>()
                        .UsePersistedOperations(persisted =>
                            persisted
                                .SingleNode()
                                .RequirePersisted(require: false)
                                .LogNonPersistedRequests(log: true)
                        )
                );
            })
            .Build();
        await _host.NotNull().StartAsync();
        await ClearTogglesAndTheirRunsAsync(ConnectionString);
        _executor = await _host
            .NotNull()
            .Services.GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync("trax");
    }

    [OneTimeTearDown]
    public async Task Down()
    {
        await _host.NotNull().StopAsync();
        _host?.Dispose();
        await ClearTogglesAndTheirRunsAsync(ConnectionString);
    }

    [Test]
    public async Task Per_event_cost_is_one_metadata_row_one_audit_entry_and_one_notice()
    {
        var auditsBeforeStart = CountingAuditSink.Entries;
        var id = await StartAsync();
        // The writer delivers in the background: the start's own entry lands before the events are counted.
        (await UntilAsync(() => Task.FromResult(CountingAuditSink.Entries > auditsBeforeStart)))
            .Should()
            .BeTrue("the start is audited");

        var listener = new NpgsqlConnection(ConnectionString);
        await using var listenerDisposal = listener.ConfigureAwait(false);
        await listener.OpenAsync();
        var notices = 0;
        listener.Notification += (_, e) =>
        {
            if (string.Equals(e.Channel, Channel, StringComparison.Ordinal))
                Interlocked.Increment(ref notices);
        };
        var listen = new NpgsqlCommand($"LISTEN {Channel}", listener);
        await using (listen.ConfigureAwait(false))
            await listen.ExecuteNonQueryAsync();

        var runsBefore = await AdvanceRunsAsync();
        var auditsBefore = CountingAuditSink.Entries;

        var clock = TimeProvider.System.GetTimestamp();
        for (var i = 0; i < Events; i++)
            await EventAsync(id, i % 2 == 0 ? "close" : "open");
        var clockTook = TimeProvider.System.GetElapsedTime(clock);

        // Notices arrive on the listening connection only while it waits on the server.
        (
            await UntilAsync(async () =>
            {
                await listener.WaitAsync(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
                return Volatile.Read(ref notices) >= Events;
            })
        )
            .Should()
            .BeTrue($"each event sends a notice on {Channel}, per {Adr}");
        (
            await UntilAsync(() =>
                Task.FromResult(CountingAuditSink.Entries - auditsBefore >= Events)
            )
        )
            .Should()
            .BeTrue("each event's request is audited once");

        await ReportAndAssertPerEventCostAsync(
            clockTook,
            runsBefore,
            auditsBefore,
            () => Volatile.Read(ref notices)
        );
    }

    private const int ConcurrentInstances = 20;

    private const int EventsPerInstance = 25;

    /// <summary>
    /// The history's write path under concurrency: many instances moved at once, each by a run of events, and every
    /// event's history row is there, in revision order with no gap, kind and command matching, read back through the
    /// operations service the console's instance page reads. Enforces
    /// <c>Trax.StateMachine/docs/adr/0003-a-machine-instance-history-is-written-with-its-snapshot.md</c>.
    /// </summary>
    [Test]
    public async Task Every_event_writes_one_history_row_in_order_when_instances_move_at_once()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < ConcurrentInstances; i++)
            ids.Add(await StartAsync());

        var clock = TimeProvider.System.GetTimestamp();
        await Task.WhenAll(
                ids.Select(id =>
                    Task.Run(async () =>
                    {
                        for (var e = 0; e < EventsPerInstance; e++)
                            await EventAsync(id, e % 2 == 0 ? "close" : "open")
                                .ConfigureAwait(false);
                    })
                )
            )
            .WaitAsync(TimeSpan.FromMinutes(5), TimeProvider.System);
        var clockTook = TimeProvider.System.GetElapsedTime(clock);
        var perEvent = clockTook / (ConcurrentInstances * EventsPerInstance);

        var read = TimeProvider.System.GetTimestamp();
        foreach (var id in ids)
        {
            await AssertHistoryInOrderAsync(id);
        }
        var readTook = TimeProvider.System.GetElapsedTime(read);

        await TestContext
            .Out.WriteLineAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{ConcurrentInstances} instances x {EventsPerInstance} events at once: {clockTook.TotalMilliseconds:F0} ms, "
                )
                    + string.Create(
                        CultureInfo.InvariantCulture,
                        $"{perEvent.TotalMilliseconds:F2} ms per event; {ConcurrentInstances} histories read in "
                    )
                    + string.Create(
                        CultureInfo.InvariantCulture,
                        $"{readTook.TotalMilliseconds:F0} ms"
                    )
            )
            .ConfigureAwait(false);
        perEvent
            .Should()
            .BeLessThan(PerEventBudget, "the history row keeps an event's cost bounded");
    }

    private static async Task ReportAndAssertPerEventCostAsync(
        TimeSpan clockTook,
        long runsBefore,
        long auditsBefore,
        Func<int> notices
    )
    {
        var perEvent = clockTook / Events;
        var runsSince = await AdvanceRunsAsync().ConfigureAwait(false) - runsBefore;
        await TestContext
            .Out.WriteLineAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Events} events: {clockTook.TotalMilliseconds:F0} ms, {perEvent.TotalMilliseconds:F2} ms each; "
                )
                    + string.Create(
                        CultureInfo.InvariantCulture,
                        $"runs {runsSince}, audits {CountingAuditSink.Entries - auditsBefore}, "
                    )
                    + string.Create(CultureInfo.InvariantCulture, $"notices {notices()}")
            )
            .ConfigureAwait(false);

        (await AdvanceRunsAsync().ConfigureAwait(false) - runsBefore)
            .Should()
            .Be(Events, "each event records one run of the internal advance train, per " + Adr);
        (CountingAuditSink.Entries - auditsBefore).Should().Be(Events, "one audit entry per event");
        notices().Should().Be(Events, "one notice per event, coalesced to none fewer");
        perEvent.Should().BeLessThan(PerEventBudget, "an event's cost is bounded");
    }

    /// <summary>Reads one instance's history through the operations service and checks every row is there, in order.</summary>
    private async Task AssertHistoryInOrderAsync(Guid id)
    {
        var scope = _host.NotNull().Services.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var page = await scope
            .ServiceProvider.GetRequiredService<IOperationsService>()
            .GetMachineInstanceTransitionsAsync(
                new MachineInstanceKey(
                    "stress-toggle",
                    Trax.Effect.Enums.SnapshotOwnerKind.User,
                    id,
                    await RowIdAsync(id).ConfigureAwait(false)
                ),
                beforeRevision: null,
                100,
                CancellationToken.None
            )
            .ConfigureAwait(false);
        var oldestFirst = page.NotNull().Items.Reverse().ToList();
        oldestFirst
            .Select(t => t.Revision)
            .Should()
            .Equal(
                Enumerable.Range(1, EventsPerInstance + 1).Select(r => (long)r),
                "every event adds one row at its revision, none lost or doubled under load, per "
                    + "Trax.StateMachine/docs/adr/0003-a-machine-instance-history-is-written-with-its-snapshot.md"
            );
        oldestFirst[0].Kind.Should().Be(Trax.Effect.Enums.SnapshotTransitionKind.Start);
        oldestFirst
            .Skip(1)
            .Select(t => t.Trigger)
            .Should()
            .Equal(
                Enumerable.Range(0, EventsPerInstance).Select(e => e % 2 == 0 ? "Close" : "Open")
            );
    }

    private static async Task<long> RowIdAsync(Guid id)
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            var command = new NpgsqlCommand(
                "SELECT row_id FROM trax.snapshot_draft WHERE machine = 'stress-toggle' AND id = @id",
                connection
            );
            await using (command.ConfigureAwait(false))
            {
                command.Parameters.AddWithValue("id", id);
                return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false)).NotNull();
            }
        }
    }

    private async Task<Guid> StartAsync()
    {
        var data = await ExecuteAsync(
                $"mutation {{ machines {{ stressToggle {{ start(input: {{ label: \"stress\" }}, requestId: \"{Guid.NewGuid():N}\") {{ id problem {{ code message }} }} }} }} }}"
            )
            .ConfigureAwait(false);
        var start = data.GetProperty("machines").GetProperty("stressToggle").GetProperty("start");
        if (start.GetProperty("problem").ValueKind == JsonValueKind.Object)
            Assert.Fail($"start was refused: {start.GetProperty("problem").GetRawText()}");
        return Guid.Parse(start.GetProperty("id").GetString().NotNull());
    }

    private Task<JsonElement> EventAsync(Guid id, string field) =>
        ExecuteAsync(
            $"mutation {{ machines {{ stressToggle {{ {field}(id: \"{id}\", requestId: \"{Guid.NewGuid():N}\") {{ revision problem {{ code }} }} }} }} }}"
        );

    private async Task<JsonElement> ExecuteAsync(string document)
    {
        var result = await _executor
            .NotNull()
            .ExecuteAsync(
                OperationRequestBuilder
                    .New()
                    .SetDocument(document)
                    .SetGlobalState(
                        nameof(ClaimsPrincipal),
                        new ClaimsPrincipal(
                            new ClaimsIdentity(
                                [new Claim(ClaimTypes.Name, FixedPrincipal.User)],
                                "Stress"
                            )
                        )
                    )
                    .Build()
            )
            .ConfigureAwait(false);
        var response = JsonDocument.Parse(((OperationResult)result).ToJson()).RootElement.Clone();
        if (response.TryGetProperty("errors", out var errors))
            Assert.Fail($"The request failed: {errors[0].GetProperty("message").GetString()}");
        return response.GetProperty("data");
    }

    /// <summary>
    /// Deletes the toggles and the runs of the machine trains that moved them, so every run starts
    /// from none and the fixtures after this one see the seed. Ten thousand runs left at the top of
    /// the id range are the newest the newest-first reads find: a failure-text search that reads
    /// the newest ten thousand ids first found none of the seed's failures there and sorted all of
    /// its 600,000 matches instead, 340 ms for that sort alone in the runner VM against a 300 ms
    /// budget.
    /// </summary>
    internal static async Task ClearTogglesAndTheirRunsAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            var command = new NpgsqlCommand(
                "DELETE FROM trax.snapshot_draft WHERE machine = 'stress-toggle'; "
                    + "DELETE FROM trax.metadata WHERE name LIKE 'Trax.StateMachine.%'",
                connection
            );
            await using (command.ConfigureAwait(false))
            {
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<long> AdvanceRunsAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            var command = new NpgsqlCommand(
                "SELECT count(*) FROM trax.metadata WHERE name = @name",
                connection
            );
            await using (command.ConfigureAwait(false))
            {
                command.Parameters.AddWithValue(
                    "name",
                    typeof(IAdvanceSnapshot).FullName.NotNull()
                );
                return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false)).NotNull();
            }
        }
    }

    private static async Task<bool> UntilAsync(Func<Task<bool>> condition)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            while (!await condition().ConfigureAwait(false))
                // determinism: the poll interval of a wait bounded by the timeout above.
                await Task.Delay(25, deadline.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private sealed class FixedPrincipal : ISnapshotPrincipal
    {
        public const string User = "stress-user";

        public string? CurrentUserKey => User;
    }

    /// <summary>Counts every audit entry the writer delivers.</summary>
    public sealed class CountingAuditSink : ITraxAuditSink
    {
        private static long _entries;

        public static long Entries => Interlocked.Read(ref _entries);

        public Task WriteAsync(IReadOnlyList<TraxAuditEntry> batch, CancellationToken ct)
        {
            Interlocked.Add(ref _entries, batch.Count);
            return Task.CompletedTask;
        }
    }
}
