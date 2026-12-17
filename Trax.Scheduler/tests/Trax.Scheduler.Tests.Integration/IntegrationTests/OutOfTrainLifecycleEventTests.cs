using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Effect.Configuration.TraxBuilder;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Data.Services.SqlDialect;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.Models.Manifest;
using Trax.Effect.Models.Manifest.DTOs;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Models.Metadata.DTOs;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Effect.Provider.Parameter.Extensions;
using Trax.Effect.Services.TrainLifecycleHook;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.JobSubmitter;
using Trax.Scheduler.Services.ManifestManagerPollingService;
using Trax.Scheduler.Services.Operations;
using Trax.Scheduler.Services.SchedulerStartupService;
using Trax.Scheduler.Tests.Integration.Fakes.Trains;
using Trax.Scheduler.Tests.Integration.Fixtures;
using Trax.Scheduler.Trains.JobDispatcher;
using Trax.Scheduler.Trains.JobRunner;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests;

/// <summary>
/// A run the scheduler moves to <c>Failed</c> or <c>Cancelled</c> itself, with no train running
/// to publish the outcome, still reaches the lifecycle hooks, once: a subscriber following the run
/// is told it ended. Each path publishes only the runs its own write moved, so a second pass over
/// the same rows publishes nothing.
/// </summary>
/// <remarks>
/// Every publish is awaited by the path that makes it, so each assertion follows the call that
/// published, with no waiting.
/// </remarks>
[TestFixture]
[NonParallelizable]
public class OutOfTrainLifecycleEventTests
{
    private static readonly string TrainName = typeof(ISchedulerTestTrain).FullName.NotNull();

    private ServiceProvider? _provider;
    private readonly LifecycleRecorder _lifecycle = new();

    [OneTimeSetUp]
    public void RunBeforeAnyTests()
    {
        _provider = new ServiceCollection()
            .AddLogging(x => x.AddConsole().SetMinimumLevel(LogLevel.Information))
            .AddTrax(trax =>
                trax.AddEffects(effects =>
                        effects
                            .SaveTrainParameters()
                            .UsePostgres(TestPostgres.ConnectionString)
                            .AddJson()
                            .AddLifecycleHook<RecordingLifecycleHook>()
                    )
                    .AddMediator(typeof(AssemblyMarker).Assembly, typeof(JobRunnerTrain).Assembly)
                    .AddScheduler(scheduler =>
                        scheduler.OverrideSubmitter(s =>
                            s.AddScoped<IJobSubmitter, UnreachableSubmitter>()
                        )
                    )
            )
            .AddSingleton(_lifecycle)
            .AddScoped<IDataContext>(sp =>
                (IDataContext)sp.GetRequiredService<IDataContextProviderFactory>().Create()
            )
            .BuildServiceProvider();

        var config = _provider.NotNull().GetRequiredService<SchedulerConfiguration>();
        config.StalePendingTimeout = TimeSpan.FromMinutes(1);
        config.StaleInProgressTimeout = TimeSpan.FromMinutes(1);
    }

    [OneTimeTearDown]
    public async Task RunAfterAnyTests()
    {
        if (_provider is not null)
            await _provider.DisposeAsync();
    }

    [SetUp]
    public async Task TestSetUp()
    {
        var scope = _provider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        await TestSetup.CleanupDatabase(scope.ServiceProvider.GetRequiredService<IDataContext>());
        _lifecycle.Clear();
    }

    [Test]
    public async Task A_reaped_InProgress_run_and_a_reaped_Pending_run_each_publish_Failed_once()
    {
        var stalePending = await SeedRunAsync(
            TrainState.Pending,
            TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(-1)
        );
        var staleInProgress = await SeedRunAsync(
            TrainState.InProgress,
            TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(-1)
        );

        // The real leader path: the reapers write inside the leader transaction, and their events
        // go out once it commits.
        var polling = new ManifestManagerPollingService(
            _provider.NotNull(),
            _provider.NotNull().GetRequiredService<SchedulerConfiguration>(),
            NullLogger<ManifestManagerPollingService>.Instance,
            _provider.NotNull().GetRequiredService<ISqlDialect>()
        );

        await polling.RunManifestManager(CancellationToken.None);

        _lifecycle
            .Events.Should()
            .BeEquivalentTo([
                ("Failed", stalePending, TrainState.Failed),
                ("StateChanged", stalePending, TrainState.Failed),
                ("Failed", staleInProgress, TrainState.Failed),
                ("StateChanged", staleInProgress, TrainState.Failed),
            ]);
        _lifecycle
            .FailureTypes.Should()
            .BeEquivalentTo(
                ["StalePendingTimeout", "StaleInProgressTimeout"],
                "the event carries the failure the reaper recorded, as a train's failure does"
            );

        await polling.RunManifestManager(CancellationToken.None);

        _lifecycle
            .Events.Should()
            .HaveCount(4, "a second pass finds both runs already Failed and publishes nothing");
    }

    [Test]
    public async Task The_runs_a_reaper_failed_are_published_side_by_side_each_once()
    {
        var stale = new List<long>();
        for (var i = 0; i < 4; i++)
            stale.Add(
                await SeedRunAsync(
                    TrainState.InProgress,
                    TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(-1)
                )
            );

        // Each OnFailed waits for a second one to be in flight with it, or gives up after a while.
        _lifecycle.MeetOnFailed(TimeSpan.FromSeconds(5));

        var polling = new ManifestManagerPollingService(
            _provider.NotNull(),
            _provider.NotNull().GetRequiredService<SchedulerConfiguration>(),
            NullLogger<ManifestManagerPollingService>.Instance,
            _provider.NotNull().GetRequiredService<ISqlDialect>()
        );
        await polling.RunManifestManager(CancellationToken.None);

        _lifecycle
            .Alone.Should()
            .Be(
                0,
                "a reaper's runs are published several at a time, so one slow hook does not hold up the rest"
            );
        _lifecycle
            .Events.Where(e => string.Equals(e.Event, "Failed", StringComparison.Ordinal))
            .Select(e => e.Id)
            .Should()
            .BeEquivalentTo(stale, "the one statement that failed them all published each once");
    }

    [Test]
    public async Task A_cancelled_run_no_live_host_acknowledged_publishes_Failed_once()
    {
        var config = _provider.NotNull().GetRequiredService<SchedulerConfiguration>();
        var staleInProgress = config.StaleInProgressTimeout;
        var grace = config.UnacknowledgedCancelGrace;
        // The stale timeout is kept out of reach, so only the unacknowledged-cancel pass can fail it.
        config.StaleInProgressTimeout = TimeSpan.FromHours(24);
        config.UnacknowledgedCancelGrace = TimeSpan.FromMinutes(15);
        try
        {
            // A 20-minute timeout and a 15-minute grace, 40 minutes in, on a host that never beat.
            var cancelled = await SeedCancelledRunAsync(
                timeoutSeconds: 1200,
                startedMinutesAgo: 40
            );

            await RunManifestManagerAsync();

            _lifecycle
                .Events.Should()
                .Equal(
                    ("Failed", cancelled, TrainState.Failed),
                    ("StateChanged", cancelled, TrainState.Failed)
                );
            _lifecycle.FailureTypes.Should().Equal("CancellationNotAcknowledged");

            await RunManifestManagerAsync();

            _lifecycle
                .Events.Should()
                .HaveCount(2, "a second pass finds the run already Failed and publishes nothing");
        }
        finally
        {
            config.StaleInProgressTimeout = staleInProgress;
            config.UnacknowledgedCancelGrace = grace;
        }
    }

    [Test]
    public async Task A_cancelled_run_past_the_grace_and_the_stale_timeout_is_failed_once_as_unacknowledged()
    {
        var config = _provider.NotNull().GetRequiredService<SchedulerConfiguration>();
        var grace = config.UnacknowledgedCancelGrace;
        config.UnacknowledgedCancelGrace = TimeSpan.FromMinutes(15);
        try
        {
            // Two hours in on a one-minute timeout: past the one-minute stale timeout this fixture
            // sets, and past the timeout and the grace. The unacknowledged-cancel pass runs first
            // and fails it; the stale pass then finds it Failed and leaves it.
            var cancelled = await SeedCancelledRunAsync(timeoutSeconds: 60, startedMinutesAgo: 120);

            await RunManifestManagerAsync();

            _lifecycle
                .Events.Should()
                .Equal(
                    ("Failed", cancelled, TrainState.Failed),
                    ("StateChanged", cancelled, TrainState.Failed)
                );
            _lifecycle.FailureTypes.Should().Equal("CancellationNotAcknowledged");
            var stored = (await StoredRunsAsync()).Single();
            stored.TrainState.Should().Be(TrainState.Failed);
            stored.FailureException.Should().Be("CancellationNotAcknowledged");
        }
        finally
        {
            config.UnacknowledgedCancelGrace = grace;
        }
    }

    [Test]
    public async Task An_operator_cancel_of_a_pending_run_publishes_Cancelled_once()
    {
        var pending = await SeedRunAsync(
            TrainState.Pending,
            TimeProvider.System.GetUtcNow().UtcDateTime
        );

        var scope = _provider.NotNull().CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var result = await scope
                .ServiceProvider.GetRequiredService<IOperationsService>()
                .CancelExecutionsAsync([pending], CancellationToken.None);
            result.Success.Should().BeTrue(result.Message);
        }

        _lifecycle
            .Events.Should()
            .BeEmpty("the cancel only flags the run; it ends when a runner reaches it");

        // The job reaches a runner, which records it Cancelled without running it; then a second
        // delivery of the same job finds it Cancelled already.
        for (var delivery = 0; delivery < 2; delivery++)
        {
            var deliveryScope = _provider.NotNull().CreateAsyncScope();
            await using var scopeDisposal = deliveryScope.ConfigureAwait(false);
            await deliveryScope
                .ServiceProvider.GetRequiredService<IJobRunnerTrain>()
                .Run(new RunJobRequest(pending, new SchedulerTestInput { Value = "x" }));
        }

        _lifecycle
            .Events.Should()
            .Equal(
                ("Cancelled", pending, TrainState.Cancelled),
                ("StateChanged", pending, TrainState.Cancelled)
            );
    }

    [Test]
    public async Task A_run_failed_by_startup_recovery_publishes_Failed_once()
    {
        var stuck = await SeedRunAsync(
            TrainState.InProgress,
            TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-5)
        );

        var configuration = new SchedulerConfiguration
        {
            RecoverStuckJobsOnStartup = true,
            PruneOrphanedManifests = false,
            HasDatabaseProvider = true,
        };

        for (var start = 0; start < 2; start++)
        {
            var scope = _provider.NotNull().CreateAsyncScope();
            await using var scopeDisposal = scope.ConfigureAwait(false);
            await new SchedulerStartupService(
                scope.ServiceProvider,
                configuration,
                NullLogger<SchedulerStartupService>.Instance
            ).StartAsync(CancellationToken.None);
        }

        _lifecycle
            .Events.Should()
            .Equal(
                ("Failed", stuck, TrainState.Failed),
                ("StateChanged", stuck, TrainState.Failed)
            );
        _lifecycle.FailureTypes.Should().Equal("ServerRestart");
    }

    [Test]
    public async Task A_run_whose_submit_fails_publishes_Failed_once_without_the_submitters_detail()
    {
        var scope = _provider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var operations = scope.ServiceProvider.GetRequiredService<IOperationsService>();

        var run = () =>
            operations.RunTrainAsync(
                new RunTrainInput(TrainName, """{"value":"x"}"""),
                CancellationToken.None
            );

        await run.Should().ThrowAsync<HttpRequestException>();

        var failed = await StoredRunsAsync();
        failed.Should().ContainSingle().Which.TrainState.Should().Be(TrainState.Failed);
        var id = failed.Single().Id;

        _lifecycle
            .Events.Should()
            .Equal(("Failed", id, TrainState.Failed), ("StateChanged", id, TrainState.Failed));
        _lifecycle
            .FailureTypes.Should()
            .Equal(
                [DispatchFailure.Failed],
                "the submitter's detail stays on the row, as for a failed dispatch"
            );
        _lifecycle.FailureReasons.Should().NotContain(r => r.Contains("unreachable"));
    }

    private async Task<long> SeedRunAsync(TrainState state, DateTime startTime)
    {
        var scope = _provider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var context = scope.ServiceProvider.GetRequiredService<IDataContext>();

        var metadata = Metadata.Create(
            new CreateMetadata
            {
                Name = TrainName,
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = null,
            },
            TimeProvider.System
        );
        await context.Track(metadata).ConfigureAwait(false);
        await context.SaveChanges(CancellationToken.None).ConfigureAwait(false);

        await context
            .Metadatas.Where(m => m.Id == metadata.Id)
            .ExecuteUpdateAsync(s =>
                s.SetProperty(m => m.TrainState, state).SetProperty(m => m.StartTime, startTime)
            )
            .ConfigureAwait(false);

        return metadata.Id;
    }

    private Task RunManifestManagerAsync() =>
        new ManifestManagerPollingService(
            _provider.NotNull(),
            _provider.NotNull().GetRequiredService<SchedulerConfiguration>(),
            NullLogger<ManifestManagerPollingService>.Instance,
            _provider.NotNull().GetRequiredService<ISqlDialect>()
        ).RunManifestManager(CancellationToken.None);

    /// <summary>
    /// An InProgress run of a disabled manifest with the given timeout, cancellation requested,
    /// whose host instance has no heartbeat row.
    /// </summary>
    private async Task<long> SeedCancelledRunAsync(int timeoutSeconds, int startedMinutesAgo)
    {
        var scope = _provider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var context = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var cancellationRequested = true;

        var group = await TestSetup
            .CreateAndSaveManifestGroup(context, name: $"group-{Guid.NewGuid():N}")
            .ConfigureAwait(false);
        var manifest = Manifest.Create(
            new CreateManifest
            {
                Name = typeof(SchedulerTestTrain),
                IsEnabled = false,
                ScheduleType = ScheduleType.Interval,
                IntervalSeconds = 3600,
                Properties = new SchedulerTestInput { Value = "unacknowledged" },
            }
        );
        manifest.ManifestGroupId = group.Id;
        manifest.TimeoutSeconds = timeoutSeconds;
        await context.Track(manifest).ConfigureAwait(false);
        await context.SaveChanges(CancellationToken.None).ConfigureAwait(false);

        var metadata = Metadata.Create(
            new CreateMetadata
            {
                Name = TrainName,
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = null,
                ManifestId = manifest.Id,
            },
            TimeProvider.System
        );
        await context.Track(metadata).ConfigureAwait(false);
        await context.SaveChanges(CancellationToken.None).ConfigureAwait(false);

        await context
            .Metadatas.Where(m => m.Id == metadata.Id)
            .ExecuteUpdateAsync(s =>
                s.SetProperty(m => m.TrainState, TrainState.InProgress)
                    .SetProperty(
                        m => m.StartTime,
                        TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-startedMinutesAgo)
                    )
                    .SetProperty(m => m.CancellationRequested, cancellationRequested)
                    .SetProperty(m => m.HostInstanceId, $"lambda-{Guid.NewGuid():N}")
            )
            .ConfigureAwait(false);

        return metadata.Id;
    }

    private async Task<List<Metadata>> StoredRunsAsync()
    {
        var scope = _provider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        return await scope
            .ServiceProvider.GetRequiredService<IDataContext>()
            .Metadatas.AsNoTracking()
            .Where(m => m.Name == TrainName)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The lifecycle events of the test train's runs, across every scope. The scheduler's own
    /// trains publish their own events, which are left out.
    /// </summary>
    private sealed class LifecycleRecorder
    {
        private readonly List<(string Event, long Id, TrainState State)> _events = [];
        private readonly List<(string? Type, string? Reason)> _failures = [];

        public IReadOnlyList<(string Event, long Id, TrainState State)> Events
        {
            get
            {
                lock (_events)
                    return _events.ToList();
            }
        }

        /// <summary>The failure type each <c>OnFailed</c> exception carried.</summary>
        public IReadOnlyList<string?> FailureTypes
        {
            get
            {
                lock (_failures)
                    return _failures.Select(f => f.Type).ToList();
            }
        }

        /// <summary>The failure reason each <c>OnFailed</c> run showed its hooks.</summary>
        public IReadOnlyList<string> FailureReasons
        {
            get
            {
                lock (_failures)
                    return _failures.Select(f => f.Reason ?? string.Empty).ToList();
            }
        }

        public void Add(string name, Metadata metadata)
        {
            if (!string.Equals(metadata.Name, TrainName, StringComparison.Ordinal))
                return;
            lock (_events)
                _events.Add((name, metadata.Id, metadata.TrainState));
        }

        public void AddFailure(Metadata metadata, Exception exception)
        {
            if (!string.Equals(metadata.Name, TrainName, StringComparison.Ordinal))
                return;
            var data = exception.Data["TrainExceptionData"] as TrainExceptionData;
            lock (_failures)
                _failures.Add((data?.Type, metadata.FailureReason));
        }

        private TimeSpan? _meetWithin;
        private TaskCompletionSource _met = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inFlight;
        private int _alone;

        /// <summary>How many <c>OnFailed</c> calls met no other in flight with them.</summary>
        public int Alone => Volatile.Read(ref _alone);

        /// <summary>Makes each <c>OnFailed</c> wait, up to <paramref name="within"/>, for a second one in flight.</summary>
        public void MeetOnFailed(TimeSpan within) => _meetWithin = within;

        public async Task MeetAsync()
        {
            if (_meetWithin is not { } within)
                return;
            if (Interlocked.Increment(ref _inFlight) >= 2)
                _met.TrySetResult();
            try
            {
                await _met.Task.WaitAsync(within, TimeProvider.System).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Interlocked.Increment(ref _alone);
            }
        }

        public void Clear()
        {
            lock (_events)
                _events.Clear();
            lock (_failures)
                _failures.Clear();
            _meetWithin = null;
            _met = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _inFlight = 0;
            _alone = 0;
        }
    }

    private sealed class RecordingLifecycleHook(LifecycleRecorder recorder) : ITrainLifecycleHook
    {
        public Task OnStarted(Metadata metadata, CancellationToken ct) =>
            Record("Started", metadata);

        public Task OnCompleted(Metadata metadata, CancellationToken ct) =>
            Record("Completed", metadata);

        public async Task OnFailed(Metadata metadata, Exception exception, CancellationToken ct)
        {
            if (string.Equals(metadata.Name, TrainName, StringComparison.Ordinal))
                await recorder.MeetAsync().ConfigureAwait(false);
            recorder.AddFailure(metadata, exception);
            await Record("Failed", metadata).ConfigureAwait(false);
        }

        public Task OnCancelled(Metadata metadata, CancellationToken ct) =>
            Record("Cancelled", metadata);

        public Task OnStateChanged(Metadata metadata, CancellationToken ct) =>
            Record("StateChanged", metadata);

        private Task Record(string name, Metadata metadata)
        {
            recorder.Add(name, metadata);
            return Task.CompletedTask;
        }
    }

    /// <summary>A submitter whose remote worker cannot be reached.</summary>
    private sealed class UnreachableSubmitter : IJobSubmitter
    {
        private const string Detail = "Simulated submit failure: remote worker unreachable";

        public Task<string> EnqueueAsync(long metadataId) => throw new HttpRequestException(Detail);

        public Task<string> EnqueueAsync(long metadataId, object input) =>
            throw new HttpRequestException(Detail);

        public Task<string> EnqueueAsync(long metadataId, CancellationToken cancellationToken) =>
            throw new HttpRequestException(Detail);

        public Task<string> EnqueueAsync(
            long metadataId,
            object input,
            CancellationToken cancellationToken
        ) => throw new HttpRequestException(Detail);
    }
}
