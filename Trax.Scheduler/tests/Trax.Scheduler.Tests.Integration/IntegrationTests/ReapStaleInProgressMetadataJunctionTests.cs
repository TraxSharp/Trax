using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Core.Functional;
using Trax.Effect.Data.Testing;
using Trax.Effect.Enums;
using Trax.Effect.Models.Manifest;
using Trax.Effect.Models.Manifest.DTOs;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Models.Metadata.DTOs;
using Trax.Scheduler.Configuration;
using Trax.Scheduler.Tests.Integration.Fakes.Trains;
using Trax.Scheduler.Tests.Integration.Fixtures;
using Trax.Scheduler.Trains.ManifestManager;
using Trax.Scheduler.Trains.ManifestManager.Junctions;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests;

/// <summary>
/// Integration tests for ReapStaleInProgressMetadataJunction which runs in the ManifestManagerTrain
/// chain to automatically fail InProgress metadata that has not completed within the configured timeout.
///
/// <para>Enforces <c>docs/adr/0023-a-cancelled-run-no-live-host-acknowledges-fails-after-a-grace.md</c>.</para>
/// </summary>
[TestFixture]
[Property("adr", "docs/adr/0023-a-cancelled-run-no-live-host-acknowledges-fails-after-a-grace.md")]
public class ReapStaleInProgressMetadataJunctionTests : TestSetup
{
    private const string Adr =
        "docs/adr/0023-a-cancelled-run-no-live-host-acknowledges-fails-after-a-grace.md";

    private IManifestManagerTrain? _train;
    private SchedulerConfiguration? _config;
    private TimeSpan _previousCancelGrace;

    public override async Task TestSetUp()
    {
        await base.TestSetUp().ConfigureAwait(false);
        _train = Scope.ServiceProvider.GetRequiredService<IManifestManagerTrain>();
        _config = Scope.ServiceProvider.GetRequiredService<SchedulerConfiguration>();

        // Prevent the stale-pending reaper from interfering with test data. The default job timeout
        // is kept below every stale timeout the tests set, so a run is reaped at exactly the stale
        // timeout: a longer DefaultJobTimeout would extend the reaper's threshold to match it.
        _config.NotNull().StalePendingTimeout = TimeSpan.FromHours(24);
        _config.NotNull().DefaultJobTimeout = TimeSpan.FromSeconds(1);
        // A one-second job timeout gets every seeded run cancelled in the same cycle, and the
        // seeded runs have no host that beats, so keep the unacknowledged-cancel path out of the
        // stale timeout's tests; the region that tests it sets its own.
        _previousCancelGrace = _config.NotNull().UnacknowledgedCancelGrace;
        _config.NotNull().UnacknowledgedCancelGrace = TimeSpan.FromHours(24);
    }

    [TearDown]
    public async Task ReapStaleInProgressMetadataJunctionTestsTearDown()
    {
        _config.NotNull().UnacknowledgedCancelGrace = _previousCancelGrace;
        if (_train is IDisposable disposable)
            disposable.Dispose();
    }

    #region StaleInProgress

    [Test]
    public async Task Run_StaleInProgressMetadata_MarkedAsFailed()
    {
        // Arrange — InProgress metadata started well beyond the stale in-progress timeout
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded.TrainState.Should().Be(TrainState.Failed);
        loaded.EndTime.Should().NotBeNull();
        loaded.FailureReason.Should().Contain("stale in-progress timeout");
        loaded.FailureException.Should().Be("StaleInProgressTimeout");
        loaded.FailureJunction.Should().Be("ReapStaleInProgressMetadataJunction");
    }

    [LeavesStuckRuns(
        "Seeds an in-progress run that no host is running, too recent for the reaper to fail."
    )]
    [Test]
    public async Task Run_RecentInProgressMetadata_NotAffected()
    {
        // Arrange — InProgress metadata started recently (within timeout)
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-10)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded
            .TrainState.Should()
            .Be(TrainState.InProgress, "recent in-progress metadata should not be reaped");
    }

    [Test]
    public async Task Run_PendingMetadata_NotAffected()
    {
        // Arrange — Pending metadata (not InProgress) started long ago
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.Pending,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded
            .TrainState.Should()
            .Be(
                TrainState.Pending,
                "Pending metadata is handled by ReapStalePendingMetadataJunction, not the stale in-progress reaper"
            );
    }

    [Test]
    public async Task Run_CompletedMetadata_NotAffected()
    {
        // Arrange — Completed metadata (already terminal)
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.Completed,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded.TrainState.Should().Be(TrainState.Completed);
    }

    [Test]
    public async Task Run_FailedMetadata_NotAffected()
    {
        // Arrange — Failed metadata (already terminal)
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.Failed,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded.TrainState.Should().Be(TrainState.Failed);
    }

    [Test]
    public async Task Run_CancelledMetadata_NotAffected()
    {
        // Arrange — Cancelled metadata (already terminal)
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.Cancelled,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded.TrainState.Should().Be(TrainState.Cancelled);
    }

    #endregion

    #region BatchAndMixed

    [Test]
    public async Task Run_MultipleStaleInProgressMetadata_AllMarkedAsFailed()
    {
        // Arrange — Three stale InProgress metadata records
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest1 = await CreateManifest();
        var metadata1 = await CreateMetadata(
            manifest1,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-45)
        );

        var manifest2 = await CreateManifest();
        var metadata2 = await CreateMetadata(
            manifest2,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        var manifest3 = await CreateManifest();
        var metadata3 = await CreateMetadata(
            manifest3,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(-2)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var ids = new[] { metadata1.Id, metadata2.Id, metadata3.Id };
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .ToListAsync();

        loaded.Should().HaveCount(3);
        loaded
            .Should()
            .AllSatisfy(m =>
            {
                m.TrainState.Should().Be(TrainState.Failed);
                m.EndTime.Should().NotBeNull();
                m.FailureReason.Should().Contain("stale in-progress timeout");
            });
    }

    [LeavesStuckRuns(
        "Seeds an in-progress run that no host is running, too recent for the reaper to fail."
    )]
    [Test]
    public async Task Run_MixOfStaleAndRecent_OnlyStaleFailed()
    {
        // Arrange — One stale, one recent
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var staleManifest = await CreateManifest();
        var staleMetadata = await CreateMetadata(
            staleManifest,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        var recentManifest = await CreateManifest();
        var recentMetadata = await CreateMetadata(
            recentManifest,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-5)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var staleLoaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == staleMetadata.Id);
        staleLoaded
            .TrainState.Should()
            .Be(TrainState.Failed, "stale in-progress metadata should be reaped");

        var recentLoaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == recentMetadata.Id);
        recentLoaded
            .TrainState.Should()
            .Be(TrainState.InProgress, "recent in-progress metadata should remain");
    }

    #endregion

    #region EdgeCases

    [Test]
    public async Task Run_NoManifests_CompletesWithoutErrors()
    {
        // Arrange — No manifests, no metadata
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        // Act & Assert
        var act = async () => await _train.NotNull().Run(Unit.Default).ConfigureAwait(false);
        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task Run_ConfigurableTimeout_RespectsCustomValue()
    {
        // Arrange — Short timeout, InProgress metadata that's old enough
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromSeconds(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-1)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded
            .TrainState.Should()
            .Be(TrainState.Failed, "60 seconds > 30 second timeout, should be reaped");
    }

    [LeavesStuckRuns(
        "Seeds an in-progress run that no host is running, too recent for the reaper to fail."
    )]
    [Test]
    public async Task Run_TimeoutEdge_WithinBoundaryNotReaped()
    {
        // Arrange — InProgress metadata started within the timeout boundary
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest();
        var metadata = await CreateMetadata(
            manifest,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-25)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded
            .TrainState.Should()
            .Be(TrainState.InProgress, "metadata within timeout should not be reaped");
    }

    [Test]
    public async Task Run_StaleInProgressMetadata_FeedsIntoDeadLetterPipeline()
    {
        // Arrange — Manifest with maxRetries=0 and one stale InProgress metadata.
        // After the reaper marks it Failed, ReapFailedJobsJunction should dead-letter it
        // in the same ManifestManager cycle.
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var manifest = await CreateManifest(maxRetries: 0);
        var metadata = await CreateMetadata(
            manifest,
            TrainState.InProgress,
            startTime: TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
        );

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert — metadata should be Failed AND a dead letter should exist
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);
        loaded.TrainState.Should().Be(TrainState.Failed);

        var deadLetters = await DataContext
            .DeadLetters.Where(dl => dl.ManifestId == manifest.Id)
            .ToListAsync();
        deadLetters
            .Should()
            .HaveCount(
                1,
                "ReapFailedJobsJunction should dead-letter the manifest in the same cycle"
            );
    }

    [Test]
    public async Task Run_MetadataWithoutManifest_StillReaped()
    {
        // Arrange — InProgress metadata without a manifest (manual/ad-hoc execution)
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);

        var metadata = Metadata.Create(
            new CreateMetadata
            {
                Name = typeof(SchedulerTestTrain).FullName.NotNull(),
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = new SchedulerTestInput { Value = "ManualTest" },
                ManifestId = null,
            },
            TimeProvider.System
        );
        metadata.TrainState = TrainState.InProgress;

        await DataContext.Track(metadata);
        await DataContext.SaveChanges(CancellationToken.None);

        await DataContext
            .Metadatas.Where(m => m.Id == metadata.Id)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(
                        m => m.StartTime,
                        TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-60)
                    ),
                CancellationToken.None
            );
        DataContext.Reset();

        // Act
        await _train.NotNull().Run(Unit.Default);

        // Assert
        DataContext.Reset();
        var loaded = await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == metadata.Id);

        loaded
            .TrainState.Should()
            .Be(TrainState.Failed, "orphaned manual in-progress metadata should be reaped too");
    }

    #endregion

    #region Excluded trains

    // A train left out of MaxActiveJobs has no timeout, so the reaper judges it by its host: a forced roll kills the
    // host, and a hub that starts while drained skips the startup recovery that used to fail such a run.
    private const string ExcludedTrain = "Reap.Tests.ExcludedTrain";

    [Test]
    public async Task Run_ExcludedRunWhoseHostStoppedBeating_IsFailed()
    {
        var host = await Heartbeat(TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(-2));
        var run = await ExcludedRun(host, startedMinutesAgo: 120);

        await RunExcluded();

        var loaded = await Load(run);
        loaded.TrainState.Should().Be(TrainState.Failed);
        loaded.FailureException.Should().Be("HostStoppedBeating");
    }

    [Test]
    public async Task Run_ExcludedRunWithNoHostHeartbeat_IsFailed()
    {
        var run = await ExcludedRun($"gone-{Guid.NewGuid():N}", startedMinutesAgo: 120);

        await RunExcluded();

        (await Load(run)).TrainState.Should().Be(TrainState.Failed);
    }

    [LeavesStuckRuns(
        "Seeds a long excluded run on a live host, which the reaper must leave alone."
    )]
    [Test]
    public async Task Run_LongExcludedRunOnALiveHost_IsNotReaped()
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var host = await Heartbeat(now, startedAt: now.AddMinutes(-700));
        var run = await ExcludedRun(host, startedMinutesAgo: 600);

        await RunExcluded();

        (await Load(run))
            .TrainState.Should()
            .Be(TrainState.InProgress, "its host still beats, so the run may still be working");
    }

    [Test]
    public async Task Run_ExcludedRunWhoseInstanceIdALaterProcessReuses_IsFailed()
    {
        // A pod replaced under the same name, with dotnet as PID 1 again, beats under the dead
        // process's instance id. Its row started after the run did, so it does not vouch for it.
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var host = await Heartbeat(now, startedAt: now.AddMinutes(-30));
        var run = await ExcludedRun(host, startedMinutesAgo: 120);

        await RunExcluded();

        var loaded = await Load(run);
        loaded.TrainState.Should().Be(TrainState.Failed, "the process that ran it is gone");
        loaded.FailureException.Should().Be("HostStoppedBeating");
    }

    [LeavesStuckRuns(
        "Seeds an excluded run its host started just before its first beat, which the reaper must leave alone."
    )]
    [Test]
    public async Task Run_ExcludedRunStartedJustBeforeItsHostsFirstBeat_IsNotReaped()
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var run = await ExcludedRun(
            await Heartbeat(now, startedAt: now.AddMinutes(-120).AddSeconds(5)),
            startedMinutesAgo: 120
        );

        await RunExcluded();

        (await Load(run))
            .TrainState.Should()
            .Be(
                TrainState.InProgress,
                "a train started at startup can begin before the first beat"
            );
    }

    [LeavesStuckRuns("Seeds a recent excluded run whose host is gone, too recent for the reaper.")]
    [Test]
    public async Task Run_RecentExcludedRunOfAGoneHost_IsNotReapedYet()
    {
        var run = await ExcludedRun($"gone-{Guid.NewGuid():N}", startedMinutesAgo: 5);

        await RunExcluded();

        (await Load(run)).TrainState.Should().Be(TrainState.InProgress);
    }

    private async Task RunExcluded()
    {
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(30);
        _config.NotNull().ExcludedTrainTypeNames.Add(ExcludedTrain);
        try
        {
            await _train.NotNull().Run(Unit.Default).ConfigureAwait(false);
        }
        finally
        {
            _config.NotNull().ExcludedTrainTypeNames.Remove(ExcludedTrain);
        }
    }

    private async Task<string> Heartbeat(DateTime lastBeat, DateTime? startedAt = null)
    {
        var id = $"host-{Guid.NewGuid():N}";
        DataContext.HostHeartbeats.Add(
            new Trax.Effect.Models.HostHeartbeat.HostHeartbeat
            {
                InstanceId = id,
                HostName = id,
                HostEnvironment = "server",
                TraxVersion = "test",
                StartedAt = startedAt ?? lastBeat,
                LastHeartbeatAt = lastBeat,
            }
        );
        await DataContext.SaveChanges(CancellationToken.None).ConfigureAwait(false);
        DataContext.Reset();
        return id;
    }

    private async Task<Metadata> ExcludedRun(string host, int startedMinutesAgo)
    {
        var metadata = Metadata.Create(
            new CreateMetadata
            {
                Name = ExcludedTrain,
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = null,
            },
            TimeProvider.System
        );
        metadata.TrainState = TrainState.InProgress;
        metadata.HostInstanceId = host;
        await DataContext.Track(metadata).ConfigureAwait(false);
        await DataContext.SaveChanges(CancellationToken.None).ConfigureAwait(false);
        await DataContext
            .Metadatas.Where(m => m.Id == metadata.Id)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(
                        m => m.StartTime,
                        TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(-startedMinutesAgo)
                    ),
                CancellationToken.None
            )
            .ConfigureAwait(false);
        DataContext.Reset();
        return metadata;
    }

    private async Task<Metadata> Load(Metadata run)
    {
        DataContext.Reset();
        return await DataContext
            .Metadatas.AsNoTracking()
            .FirstAsync(m => m.Id == run.Id)
            .ConfigureAwait(false);
    }

    #endregion

    #region Unacknowledged cancels

    // A run past its 20-minute timeout was cancelled, but a Lambda killed at its deadline is not there
    // to act on it. With a grace of 15 minutes it is failed 35 minutes after it started, not at the
    // 60-minute stale timeout, unless its host still beats.

    [Test]
    public async Task Run_CancelledRunWithNoLiveHostPastTheGrace_IsFailed()
    {
        var run = await CancelledRun($"lambda-{Guid.NewGuid():N}", startedMinutesAgo: 36);

        await RunWithCancelGrace();

        var loaded = await Load(run);
        loaded
            .TrainState.Should()
            .Be(TrainState.Failed, $"nothing is left to act on its cancellation. See {Adr}");
        loaded.FailureException.Should().Be("CancellationNotAcknowledged");
        loaded.FailureJunction.Should().Be("ReapStaleInProgressMetadataJunction");
        loaded.EndTime.Should().NotBeNull();
    }

    [LeavesStuckRuns(
        "Seeds a cancelled run with no live host, still inside the grace, which the reaper must leave alone."
    )]
    [Test]
    public async Task Run_CancelledRunWithNoLiveHostInsideTheGrace_IsNotReaped()
    {
        var run = await CancelledRun($"lambda-{Guid.NewGuid():N}", startedMinutesAgo: 34);

        await RunWithCancelGrace();

        (await Load(run))
            .TrainState.Should()
            .Be(
                TrainState.InProgress,
                $"it is 14 minutes past its timeout, inside the grace. See {Adr}"
            );
    }

    [LeavesStuckRuns(
        "Seeds a cancelled run on a host that still beats, which the reaper must leave alone."
    )]
    [Test]
    public async Task Run_CancelledRunOnALiveHost_IsNotReaped()
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var host = await Heartbeat(now, startedAt: now.AddMinutes(-120));
        var run = await CancelledRun(host, startedMinutesAgo: 50);

        await RunWithCancelGrace();

        (await Load(run))
            .TrainState.Should()
            .Be(
                TrainState.InProgress,
                $"its host still beats, so the run may still be cancelling cooperatively. See {Adr}"
            );
    }

    [Test]
    public async Task Run_CancelledRunWhoseHostStoppedBeatingWithinTheGrace_IsFailed()
    {
        // The process that ran it left its row, but its last beat is older than the grace.
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var host = await Heartbeat(now.AddMinutes(-20), startedAt: now.AddMinutes(-120));
        var run = await CancelledRun(host, startedMinutesAgo: 36);

        await RunWithCancelGrace();

        var loaded = await Load(run);
        loaded
            .TrainState.Should()
            .Be(TrainState.Failed, $"its host has not beaten for longer than the grace. See {Adr}");
        loaded.FailureException.Should().Be("CancellationNotAcknowledged");
    }

    [Test]
    public async Task Run_CancelledRunWhoseInstanceIdALaterProcessReuses_IsFailed()
    {
        // A pod replaced under the same name beats under the dead process's instance id. Its row
        // started after the run did, so it does not vouch for it.
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var host = await Heartbeat(now, startedAt: now.AddMinutes(-10));
        var run = await CancelledRun(host, startedMinutesAgo: 36);

        await RunWithCancelGrace();

        var loaded = await Load(run);
        loaded.TrainState.Should().Be(TrainState.Failed, "the process that ran it is gone");
        loaded.FailureException.Should().Be("CancellationNotAcknowledged");
    }

    [Test]
    public async Task Run_CancelledRunWithNoHostInstanceId_IsFailed()
    {
        // Intended: a run with no instance id has no host that could vouch for it, as on a Lambda
        // runner, which builds no hosted services and so writes no heartbeat. Past the grace it is
        // failed like a run whose host stopped beating.
        var run = await CancelledRun(host: null, startedMinutesAgo: 36);

        await RunWithCancelGrace();

        var loaded = await Load(run);
        loaded
            .TrainState.Should()
            .Be(
                TrainState.Failed,
                $"no host is recorded that could act on its cancellation. See {Adr}"
            );
        loaded.FailureException.Should().Be("CancellationNotAcknowledged");
    }

    [LeavesStuckRuns(
        "Seeds a cancelled run of an excluded train with no heartbeat, which this path must leave alone."
    )]
    [Test]
    public async Task Run_CancelledRunOfAnExcludedTrainWithNoHeartbeat_IsNotFailedAsUnacknowledged()
    {
        // An excluded train is judged by its host alone, after ExcludedOrphanedAfter (20 minutes).
        // At 19 minutes, and 18 past a one-minute manifest timeout, only this path could fail it.
        var run = await CancelledRun(
            $"gone-{Guid.NewGuid():N}",
            startedMinutesAgo: 19,
            manifestTimeoutSeconds: 60
        );
        var excluded = typeof(SchedulerTestTrain).FullName.NotNull();
        _config.NotNull().ExcludedTrainTypeNames.Add(excluded);
        try
        {
            await RunWithCancelGrace();
        }
        finally
        {
            _config.NotNull().ExcludedTrainTypeNames.Remove(excluded);
        }

        (await Load(run))
            .TrainState.Should()
            .Be(
                TrainState.InProgress,
                $"an excluded train's run is left to the excluded-run path. See {Adr}"
            );
    }

    [LeavesStuckRuns(
        "Seeds a run past its timeout and the grace, with no live host and no cancellation requested."
    )]
    [Test]
    public async Task Run_RunNotCancelledWithNoLiveHost_IsNotReaped()
    {
        // Past its 20-minute timeout and the 15-minute grace, on no live host, but nothing asked to
        // cancel it. The junction is driven alone: in the chain CancelTimedOutJobsJunction would set
        // the flag first.
        var run = await CancelledRun(
            $"lambda-{Guid.NewGuid():N}",
            startedMinutesAgo: 40,
            cancelRequested: false
        );
        _config.NotNull().DefaultJobTimeout = TimeSpan.FromMinutes(20);
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(60);
        _config.NotNull().UnacknowledgedCancelGrace = TimeSpan.FromMinutes(15);

        await ActivatorUtilities
            .CreateInstance<ReapStaleInProgressMetadataJunction>(Scope.ServiceProvider)
            .Run(Unit.Default)
            .ConfigureAwait(false);

        var loaded = await Load(run).ConfigureAwait(false);
        loaded
            .TrainState.Should()
            .Be(
                TrainState.InProgress,
                $"only a run asked to cancel is failed by this path. See {Adr}"
            );
        loaded.CancellationRequested.Should().BeFalse();
    }

    private async Task RunWithCancelGrace()
    {
        _config.NotNull().DefaultJobTimeout = TimeSpan.FromMinutes(20);
        _config.NotNull().StaleInProgressTimeout = TimeSpan.FromMinutes(60);
        _config.NotNull().UnacknowledgedCancelGrace = TimeSpan.FromMinutes(15);
        await _train.NotNull().Run(Unit.Default).ConfigureAwait(false);
    }

    private async Task<Metadata> CancelledRun(
        string? host,
        int startedMinutesAgo,
        bool cancelRequested = true,
        int? manifestTimeoutSeconds = null
    )
    {
        var manifest = await CreateManifest().ConfigureAwait(false);
        if (manifestTimeoutSeconds is { } seconds)
        {
            await DataContext
                .Manifests.Where(m => m.Id == manifest.Id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(m => m.TimeoutSeconds, seconds),
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }

        var metadata = await CreateMetadata(
                manifest,
                TrainState.InProgress,
                startTime: TimeProvider
                    .System.GetUtcNow()
                    .UtcDateTime.AddMinutes(-startedMinutesAgo)
            )
            .ConfigureAwait(false);
        await DataContext
            .Metadatas.Where(m => m.Id == metadata.Id)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(m => m.HostInstanceId, host)
                        .SetProperty(m => m.CancellationRequested, cancelRequested),
                CancellationToken.None
            )
            .ConfigureAwait(false);
        DataContext.Reset();
        return metadata;
    }

    #endregion

    #region Helper Methods

    private async Task<Manifest> CreateManifest(int maxRetries = 3)
    {
        var group = await CreateAndSaveManifestGroup(DataContext, name: $"group-{Guid.NewGuid():N}")
            .ConfigureAwait(false);

        var manifest = Manifest.Create(
            new CreateManifest
            {
                Name = typeof(SchedulerTestTrain),
                IsEnabled = true,
                ScheduleType = ScheduleType.Interval,
                IntervalSeconds = 3600,
                MaxRetries = maxRetries,
                Properties = new SchedulerTestInput { Value = "StaleInProgressTest" },
            }
        );
        manifest.ManifestGroupId = group.Id;

        await DataContext.Track(manifest).ConfigureAwait(false);
        await DataContext.SaveChanges(CancellationToken.None).ConfigureAwait(false);
        DataContext.Reset();

        return manifest;
    }

    private async Task<Metadata> CreateMetadata(
        Manifest manifest,
        TrainState state,
        DateTime? startTime = null
    )
    {
        var metadata = Metadata.Create(
            new CreateMetadata
            {
                Name = typeof(SchedulerTestTrain).FullName.NotNull(),
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = new SchedulerTestInput { Value = "StaleInProgressTest" },
                ManifestId = manifest.Id,
            },
            TimeProvider.System
        );
        metadata.TrainState = state;

        await DataContext.Track(metadata).ConfigureAwait(false);
        await DataContext.SaveChanges(CancellationToken.None).ConfigureAwait(false);

        if (startTime.HasValue)
        {
            await DataContext
                .Metadatas.Where(m => m.Id == metadata.Id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(m => m.StartTime, startTime.Value),
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }

        DataContext.Reset();
        return metadata;
    }

    #endregion
}
