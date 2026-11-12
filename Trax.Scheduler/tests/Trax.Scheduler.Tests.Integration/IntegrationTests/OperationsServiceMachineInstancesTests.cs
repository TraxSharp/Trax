using System.Reflection;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Effect.Enums;
using Trax.Effect.Models.SnapshotDraft;
using Trax.Scheduler.Services.Operations;
using Trax.Scheduler.Tests.Integration.Fixtures;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests;

/// <summary>
/// State-machine instances as the operations surface reads them for the dashboard's State
/// machines page and the API's <c>operations.machineInstances</c>: filtered by machine, state and
/// owner kind, newest first, counted up to a cap, looked up with the owner kind always named, and
/// never carrying a snapshot's context or its owner's key.
///
/// <para>Enforces <c>Trax.Docs/adr/0022-the-dashboard-and-the-api-share-one-operation-per-action.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0022-the-dashboard-and-the-api-share-one-operation-per-action.md")]
[TestFixture]
public class OperationsServiceMachineInstancesTests : TestSetup
{
    private const string SecretContext = """{"cardNumber":"4111-1111-1111-1111"}""";

    private IOperationsService? _operations;
    private string? _machine;

    public override async Task TestSetUp()
    {
        await base.TestSetUp().ConfigureAwait(false);
        _operations = Scope.ServiceProvider.GetRequiredService<IOperationsService>();
        _machine = $"ops-machine-{Guid.NewGuid():N}";
    }

    [TearDown]
    public async Task DeleteDrafts() =>
        await DataContext
            .SnapshotDrafts.Where(x => x.Machine.StartsWith(_machine.NotNull()))
            .ExecuteDeleteAsync();

    [Test]
    public async Task Instances_are_listed_newest_first_with_what_an_operator_may_see()
    {
        var start = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        var older = await Seed(SnapshotOwnerKind.System, "Waiting", start);
        var newer = await Seed(
            SnapshotOwnerKind.User,
            "Waiting",
            start.AddMinutes(5),
            invokeToken: $"run-{Guid.NewGuid():N}"
        );

        var page = await _operations
            .NotNull()
            .GetMachineInstancesAsync(
                new MachineInstanceQuery(Machine: _machine.NotNull()),
                CancellationToken.None
            );

        page.Items.Select(i => i.RowId).Should().Equal(newer.RowId, older.RowId);
        var first = page.Items[0];
        first.Machine.Should().Be(_machine.NotNull());
        first.Id.Should().Be(newer.Id);
        first.OwnerKind.Should().Be(SnapshotOwnerKind.User);
        first.State.Should().Be("Waiting");
        first.Version.Should().Be(3);
        first.CreatedAt.Should().Be(start.AddMinutes(4));
        first.UpdatedAt.Should().Be(start.AddMinutes(5));
        first.HasLiveInvokedRun.Should().BeTrue();
        page.Items[1].HasLiveInvokedRun.Should().BeFalse();
    }

    [Test]
    public void No_operator_read_carries_a_context_or_a_user_key()
    {
        var properties = typeof(MachineInstanceRecord)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToList();

        properties
            .Should()
            .NotContain(
                ["Context", "UserKey", "InvokeToken"],
                "operators see an instance's state, timestamps, owner kind and runs, not its data "
                    + "(central docs/0046), and no operator view names the user behind a row"
            );
    }

    [Test]
    public async Task Filters_by_state_and_owner_kind_and_pages()
    {
        var at = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 5; i++)
            await Seed(SnapshotOwnerKind.System, "Running", at.AddSeconds(i));
        await Seed(SnapshotOwnerKind.User, "Running", at.AddSeconds(10));
        await Seed(SnapshotOwnerKind.System, "Done", at.AddSeconds(20));

        var running = await _operations
            .NotNull()
            .GetMachineInstancesAsync(
                new MachineInstanceQuery(
                    _machine.NotNull(),
                    "Running",
                    SnapshotOwnerKind.System,
                    Skip: 1,
                    Take: 2
                ),
                CancellationToken.None
            );
        var all = await _operations
            .NotNull()
            .GetMachineInstancesAsync(
                new MachineInstanceQuery(_machine.NotNull(), "Running", SnapshotOwnerKind.System),
                CancellationToken.None
            );

        all.Items.Should().HaveCount(5);
        all.Items.Should()
            .OnlyContain(i => i.State == "Running" && i.OwnerKind == SnapshotOwnerKind.System);
        running
            .Items.Select(i => i.RowId)
            .Should()
            .Equal(all.Items.Skip(1).Take(2).Select(i => i.RowId));
        running.Skip.Should().Be(1);
        running.Take.Should().Be(2);

        (
            await _operations
                .NotNull()
                .CountMachineInstancesAsync(
                    new MachineInstanceQuery(_machine.NotNull(), "Running"),
                    CancellationToken.None
                )
        )
            .Should()
            .Be(new MachineInstanceTotal(6, Capped: false));
    }

    [Test]
    public async Task A_page_deeper_than_the_count_cap_is_refused_as_the_api_refuses_it()
    {
        await Seed(SnapshotOwnerKind.System, "Running", TimeProvider.System.GetUtcNow());

        var deepest = await _operations
            .NotNull()
            .GetMachineInstancesAsync(
                new MachineInstanceQuery(
                    Machine: _machine.NotNull(),
                    Skip: OperationsService.MachineInstanceCountCap
                ),
                CancellationToken.None
            );
        var tooDeep = () =>
            _operations
                .NotNull()
                .GetMachineInstancesAsync(
                    new MachineInstanceQuery(
                        Machine: _machine.NotNull(),
                        Skip: OperationsService.MachineInstanceCountCap + 1
                    ),
                    CancellationToken.None
                );

        deepest.Items.Should().BeEmpty();
        deepest.Skip.Should().Be(OperationsService.MachineInstanceCountCap);
        await tooDeep
            .Should()
            .ThrowAsync<ArgumentOutOfRangeException>(
                "the API's machineInstances refuses a skip past it, and the dashboard reads the same call"
            );
    }

    [Test]
    public async Task The_state_counts_are_read_once_for_every_caller_within_a_few_seconds()
    {
        var clock = new ManualTimeProvider(TimeProvider.System.GetUtcNow());
        var operations = new OperationsService(
            Scope.ServiceProvider.GetRequiredService<Trax.Mediator.Services.TrainDiscovery.ITrainDiscoveryService>(),
            Scope.ServiceProvider.GetRequiredService<Trax.Effect.Data.Services.IDataContextFactory.IDataContextProviderFactory>(),
            new Trax.Scheduler.Configuration.SchedulerConfiguration(),
            Scope.ServiceProvider.GetRequiredService<Trax.Mediator.Services.TrainExecution.ITrainExecutionService>(),
            new ServiceCollection().AddSingleton<TimeProvider>(clock).BuildServiceProvider()
        );
        await Seed(SnapshotOwnerKind.System, "Running", TimeProvider.System.GetUtcNow());

        var first = await operations.GetMachineInstanceStateCountsAsync(
            _machine.NotNull(),
            CancellationToken.None
        );
        await Seed(SnapshotOwnerKind.System, "Running", TimeProvider.System.GetUtcNow());
        var cached = await operations.GetMachineInstanceStateCountsAsync(
            _machine.NotNull(),
            CancellationToken.None
        );
        clock.Advance(OperationsService.MachineInstanceCountCacheDuration);
        var fresh = await operations.GetMachineInstanceStateCountsAsync(
            _machine.NotNull(),
            CancellationToken.None
        );

        first.Single().Count.Should().Be(1);
        cached.Should().Equal(first, "a second poll within the window reads no table");
        fresh
            .Single()
            .Count.Should()
            .Be(2, "once the window has passed, the counts are read again");
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    [Test]
    public async Task The_count_stops_at_its_cap()
    {
        await ((DbContext)DataContext).Database.ExecuteSqlInterpolatedAsync(
            $$"""
            INSERT INTO trax.snapshot_draft (id, user_key, owner_kind, machine, version, state, context, concurrency_token, updated_at)
            SELECT gen_random_uuid(), NULL, 'system', {{_machine.NotNull()}}, 1, 'Bulk', '{}', gen_random_uuid(), now()
            FROM generate_series(1, {{OperationsService.MachineInstanceCountCap + 1}})
            """
        );

        var total = await _operations
            .NotNull()
            .CountMachineInstancesAsync(
                new MachineInstanceQuery(Machine: _machine.NotNull()),
                CancellationToken.None
            );

        total
            .Should()
            .Be(new MachineInstanceTotal(OperationsService.MachineInstanceCountCap, Capped: true));
    }

    [Test]
    public async Task A_lookup_names_the_owner_kind_so_a_users_draft_never_answers_for_a_system_instance()
    {
        var id = Guid.NewGuid();
        var at = TimeProvider.System.GetUtcNow();
        var system = await Seed(SnapshotOwnerKind.System, "Running", at, id: id);
        var user = await Seed(SnapshotOwnerKind.User, "Draft", at, id: id);

        var asSystem = await _operations
            .NotNull()
            .GetMachineInstanceAsync(
                new MachineInstanceKey(_machine.NotNull(), SnapshotOwnerKind.System, id),
                CancellationToken.None
            );
        var asUser = await _operations
            .NotNull()
            .GetMachineInstanceAsync(
                new MachineInstanceKey(_machine.NotNull(), SnapshotOwnerKind.User, id, user.RowId),
                CancellationToken.None
            );
        var crossed = await _operations
            .NotNull()
            .GetMachineInstanceAsync(
                new MachineInstanceKey(
                    _machine.NotNull(),
                    SnapshotOwnerKind.User,
                    id,
                    system.RowId
                ),
                CancellationToken.None
            );

        asSystem.NotNull().RowId.Should().Be(system.RowId);
        asSystem.State.Should().Be("Running");
        asUser.NotNull().RowId.Should().Be(user.RowId);
        asUser.State.Should().Be("Draft");
        crossed.Should().BeNull("the system's row is not a user's draft, whatever its row id");
    }

    [Test]
    public async Task A_users_draft_is_not_looked_up_without_its_row_id()
    {
        var act = () =>
            _operations
                .NotNull()
                .GetMachineInstanceAsync(
                    new MachineInstanceKey(
                        _machine.NotNull(),
                        SnapshotOwnerKind.User,
                        Guid.NewGuid()
                    ),
                    CancellationToken.None
                );

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*row id*");
    }

    [Test]
    public async Task A_users_drafts_runs_are_not_read_without_its_row_id()
    {
        var act = () =>
            _operations
                .NotNull()
                .GetMachineInstanceRunsAsync(
                    new MachineInstanceKey(
                        _machine.NotNull(),
                        SnapshotOwnerKind.User,
                        Guid.NewGuid()
                    ),
                    CancellationToken.None
                );

        await act.Should()
            .ThrowAsync<ArgumentException>()
            .WithMessage("*row id*", "an operator reads one user's draft, never every user's");
    }

    [Test]
    public async Task Counts_each_state_per_machine_and_owner_kind()
    {
        var at = TimeProvider.System.GetUtcNow();
        await Seed(SnapshotOwnerKind.System, "Running", at);
        await Seed(SnapshotOwnerKind.System, "Running", at);
        await Seed(SnapshotOwnerKind.User, "Running", at);
        await Seed(SnapshotOwnerKind.System, "Done", at);

        var counts = await _operations
            .NotNull()
            .GetMachineInstanceStateCountsAsync(_machine.NotNull(), CancellationToken.None);

        counts
            .Should()
            .Equal(
                new MachineInstanceStateCount(
                    _machine.NotNull(),
                    "Done",
                    SnapshotOwnerKind.System,
                    1
                ),
                new MachineInstanceStateCount(
                    _machine.NotNull(),
                    "Running",
                    SnapshotOwnerKind.User,
                    1
                ),
                new MachineInstanceStateCount(
                    _machine.NotNull(),
                    "Running",
                    SnapshotOwnerKind.System,
                    2
                )
            );
    }

    [Test]
    public async Task An_instance_waiting_on_a_failed_or_cancelled_run_or_an_overdue_timer_is_stuck()
    {
        var now = TimeProvider.System.GetUtcNow();
        var failedToken = Guid.NewGuid().ToString("N"); // a run's external id is 32 characters
        var runningToken = Guid.NewGuid().ToString("N"); // a run's external id is 32 characters
        var cancelledToken = Guid.NewGuid().ToString("N"); // a run's external id is 32 characters
        var failed = await Seed(SnapshotOwnerKind.System, "Waiting", now, invokeToken: failedToken);
        var running = await Seed(
            SnapshotOwnerKind.System,
            "Waiting",
            now,
            invokeToken: runningToken
        );
        var cancelled = await Seed(
            SnapshotOwnerKind.System,
            "Waiting",
            now,
            invokeToken: cancelledToken
        );
        var overdue = await Seed(SnapshotOwnerKind.System, "Timed", now);
        var notYetDue = await Seed(SnapshotOwnerKind.System, "Timed", now);
        var db = (DbContext)DataContext;
        await SeedWaitedRunsAndDueTimes(
            db,
            failedToken,
            runningToken,
            cancelledToken,
            overdue,
            notYetDue
        );

        try
        {
            var page = await _operations
                .NotNull()
                .GetMachineInstancesAsync(
                    new MachineInstanceQuery(Machine: _machine.NotNull()),
                    CancellationToken.None
                );
            var byRow = page.Items.ToDictionary(i => i.RowId);

            AssertWaitingAndOverdue(byRow, failed, running, cancelled, overdue, notYetDue);

            await AssertStuckFilterAndStateCounts(failed.RowId, cancelled.RowId, overdue.RowId);
        }
        finally
        {
            await DeleteWaitedRuns(db, failedToken, runningToken, cancelledToken);
        }
    }

    private static void AssertWaitingAndOverdue(
        Dictionary<long, MachineInstanceRecord> byRow,
        SnapshotDraft failed,
        SnapshotDraft running,
        SnapshotDraft cancelled,
        SnapshotDraft overdue,
        SnapshotDraft notYetDue
    )
    {
        byRow[failed.RowId].Stuck.Should().BeTrue("its run failed and the outcome never moved it");
        byRow[failed.RowId].WaitingOn.NotNull().TrainState.Should().Be(TrainState.Failed);
        byRow[failed.RowId].WaitingOn.NotNull().ExecutionId.Should().NotBeNull();
        byRow[running.RowId].Stuck.Should().BeFalse("its run is still in progress");
        byRow[running.RowId].WaitingOn.NotNull().TrainState.Should().Be(TrainState.InProgress);
        byRow[cancelled.RowId].Stuck.Should().BeTrue("its entry was cancelled before it started");
        byRow[cancelled.RowId].WaitingOn.NotNull().TrainState.Should().Be(TrainState.Cancelled);
        byRow[cancelled.RowId].WaitingOn.NotNull().ExecutionId.Should().BeNull();
        byRow[cancelled.RowId].WaitingOn.NotNull().WorkQueueEntryId.Should().NotBeNull();
        byRow[overdue.RowId].Overdue.Should().BeTrue();
        byRow[overdue.RowId].Stuck.Should().BeTrue();
        byRow[overdue.RowId].WaitingOn.Should().BeNull();
        byRow[notYetDue.RowId].Overdue.Should().BeFalse();
        byRow[notYetDue.RowId].DueAt.Should().NotBeNull();
        byRow[notYetDue.RowId].Stuck.Should().BeFalse();
        byRow[notYetDue.RowId]
            .InStateSince.Should()
            .Be(
                byRow[notYetDue.RowId].CreatedAt.NotNull().Value,
                "it has no recorded transition, so it has been in its state since its creation"
            );
    }

    private static async Task SeedWaitedRunsAndDueTimes(
        DbContext db,
        string failedToken,
        string runningToken,
        string cancelledToken,
        SnapshotDraft overdue,
        SnapshotDraft notYetDue
    )
    {
        await db
            .Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO trax.metadata (external_id, name, train_state, start_time, end_time, failure_class)
                VALUES ({failedToken}, 'Ops.IWaitedTrain', 'failed', now() - interval '2 minutes', now() - interval '1 minute', 'unclassified'),
                       ({runningToken}, 'Ops.IWaitedTrain', 'in_progress', now() - interval '2 minutes', NULL, 'unclassified')
                """
            )
            .ConfigureAwait(false);
        await db
            .Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO trax.work_queue (external_id, train_name, status, priority, created_at)
                VALUES ({cancelledToken}, 'Ops.IWaitedTrain', 'cancelled', 0, now())
                """
            )
            .ConfigureAwait(false);
        await db
            .Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE trax.snapshot_draft SET due_at = now() - interval '1 hour' WHERE row_id = {overdue.RowId}"
            )
            .ConfigureAwait(false);
        await db
            .Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE trax.snapshot_draft SET due_at = now() + interval '1 hour' WHERE row_id = {notYetDue.RowId}"
            )
            .ConfigureAwait(false);
    }

    private async Task AssertStuckFilterAndStateCounts(
        long failedRowId,
        long cancelledRowId,
        long overdueRowId
    )
    {
        var stuck = await _operations
            .NotNull()
            .GetMachineInstancesAsync(
                new MachineInstanceQuery(Machine: _machine.NotNull()) { Stuck = true },
                CancellationToken.None
            )
            .ConfigureAwait(false);
        stuck
            .Items.Select(i => i.RowId)
            .Should()
            .BeEquivalentTo([failedRowId, cancelledRowId, overdueRowId]);
        (
            await _operations
                .NotNull()
                .CountMachineInstancesAsync(
                    new MachineInstanceQuery(Machine: _machine.NotNull()) { Stuck = false },
                    CancellationToken.None
                )
                .ConfigureAwait(false)
        )
            .Count.Should()
            .Be(2);

        var counts = await _operations
            .NotNull()
            .GetMachineInstanceStateCountsAsync(_machine.NotNull(), CancellationToken.None)
            .ConfigureAwait(false);
        counts
            .Select(c => (c.State, c.Count, c.Stuck))
            .Should()
            .Equal(("Timed", 2L, 1L), ("Waiting", 3L, 2L));
    }

    private static async Task DeleteWaitedRuns(
        DbContext db,
        string failedToken,
        string runningToken,
        string cancelledToken
    )
    {
        await db
            .Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM trax.metadata WHERE external_id IN ({failedToken}, {runningToken})"
            )
            .ConfigureAwait(false);
        await db
            .Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM trax.work_queue WHERE external_id = {cancelledToken}"
            )
            .ConfigureAwait(false);
    }

    private async Task<SnapshotDraft> Seed(
        SnapshotOwnerKind owner,
        string state,
        DateTimeOffset updatedAt,
        Guid? id = null,
        string? invokeToken = null
    )
    {
        var row = new SnapshotDraft
        {
            Id = id ?? Guid.NewGuid(),
            OwnerKind = owner,
            UserKey = owner == SnapshotOwnerKind.User ? $"user-{Guid.NewGuid():N}" : null,
            Machine = _machine.NotNull(),
            Version = 3,
            State = state,
            Context = SecretContext,
            ConcurrencyToken = Guid.NewGuid(),
            CreatedAt = updatedAt.AddMinutes(-1),
            UpdatedAt = updatedAt,
            InvokeToken = invokeToken,
        };
        DataContext.SnapshotDrafts.Add(row);
        await DataContext.SaveChanges(CancellationToken.None).ConfigureAwait(false);
        DataContext.Reset();
        return row;
    }
}
