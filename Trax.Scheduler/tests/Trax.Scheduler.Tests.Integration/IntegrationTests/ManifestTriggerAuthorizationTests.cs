using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Trax.Core.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.Models.DeadLetter;
using Trax.Effect.Models.DeadLetter.DTOs;
using Trax.Effect.Models.Manifest;
using Trax.Effect.Models.Manifest.DTOs;
using Trax.Effect.Models.ManifestGroup;
using Trax.Effect.Models.WorkQueue;
using Trax.Mediator.Exceptions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainAuthorization;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrustedExecution;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.CancellationRegistry;
using Trax.Scheduler.Services.DeadLetterRequeue;
using Trax.Scheduler.Services.Operations;
using Trax.Scheduler.Services.TraxScheduler;
using Trax.Scheduler.Tests.Integration.Fixtures;
using Trax.Scheduler.Trains.JobRunner;
using static Trax.Scheduler.Tests.Integration.IntegrationTests.OperationsServiceAuthorizationTests;

namespace Trax.Scheduler.Tests.Integration.IntegrationTests;

/// <summary>
/// A manifest trigger and a dead-letter requeue start a run of the manifest's train, so the
/// caller is authorized for that train as a queue of it would be: a single one is refused, a
/// batch skips the manifests the caller may not run, and work that outlives the request is
/// authorized by the grant captured from it. Run against the real scheduler and operations
/// service, with an authorization service that refuses <see cref="IGuardedTrain"/> unless told
/// otherwise.
///
/// <para>Enforces Trax.Docs/adr/0017-a-callers-enqueue-goes-through-the-mediator.md.</para>
/// </summary>
[TestFixture]
[NonParallelizable]
[Property("adr", "Trax.Docs/adr/0017-a-callers-enqueue-goes-through-the-mediator.md")]
public class ManifestTriggerAuthorizationTests
{
    private ServiceProvider? _serviceProvider;
    private AsyncServiceScope _scope;
    private readonly SwitchableAuthorization _authorization = new();

    [OneTimeSetUp]
    public void RunBeforeAnyTests()
    {
        _serviceProvider = new ServiceCollection()
            .AddLogging(x => x.SetMinimumLevel(LogLevel.Warning))
            .AddSingleton<ITrainAuthorizationService>(_authorization)
            .AddTrax(trax =>
                trax.AddEffects(effects => effects.UsePostgres(TestPostgres.ConnectionString))
                    .AddMediator(typeof(AssemblyMarker).Assembly, typeof(JobRunnerTrain).Assembly)
                    .AddScheduler(scheduler => scheduler.UseInMemoryWorkers())
            )
            .AddScoped<IDataContext>(sp =>
                (IDataContext)sp.GetRequiredService<IDataContextProviderFactory>().Create()
            )
            .BuildServiceProvider();
    }

    [OneTimeTearDown]
    public async Task RunAfterAnyTests()
    {
        if (_serviceProvider is not null)
            await _serviceProvider.DisposeAsync();
    }

    [SetUp]
    public async Task TestSetUp()
    {
        _authorization.AllowGuarded = false;
        _authorization.RefuseEverything = false;
        _scope = _serviceProvider.NotNull().CreateAsyncScope();
        await TestSetup.CleanupDatabase(Db);
    }

    [TearDown]
    public async Task TestTearDown() => await _scope.DisposeAsync().ConfigureAwait(false);

    private IDataContext Db => _scope.ServiceProvider.GetRequiredService<IDataContext>();

    private IOperationsService Operations =>
        _scope.ServiceProvider.GetRequiredService<IOperationsService>();

    private ITraxScheduler Scheduler => _scope.ServiceProvider.GetRequiredService<ITraxScheduler>();

    [Test]
    public async Task A_trigger_of_a_manifest_whose_train_the_caller_may_not_run_is_refused()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));

        var act = () =>
            Operations.TriggerManifestAsync(
                guarded.ExternalId,
                delay: null,
                askAfresh: false,
                CancellationToken.None
            );

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        (await QueuedForAsync(guarded.Id)).Should().Be(0, "a refused trigger queues nothing");
    }

    [Test]
    public async Task A_trigger_the_caller_may_run_queues_the_manifest()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        _authorization.AllowGuarded = true;

        var result = await Operations.TriggerManifestAsync(
            guarded.ExternalId,
            delay: null,
            askAfresh: false,
            CancellationToken.None
        );

        result.Success.Should().BeTrue(result.Message);
        (await QueuedForAsync(guarded.Id)).Should().Be(1);
    }

    [Test]
    public async Task A_trigger_by_name_from_the_scheduler_is_refused_too()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));

        var act = () => Scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);
        var delayed = () =>
            Scheduler.TriggerAsync(
                guarded.ExternalId,
                TimeSpan.FromMinutes(1),
                CancellationToken.None
            );

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        await delayed.Should().ThrowAsync<UnauthorizedAccessException>();
        (await QueuedForAsync(guarded.Id)).Should().Be(0);
    }

    [Test]
    public async Task A_trigger_from_a_runner_only_host_is_authorized_as_on_the_scheduler_host()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        await using var runner = new ServiceCollection()
            .AddLogging(x => x.SetMinimumLevel(LogLevel.Warning))
            .AddSingleton<ITrainAuthorizationService>(_authorization)
            .AddTrax(trax =>
                trax.AddEffects(effects => effects.UsePostgres(TestPostgres.ConnectionString))
                    .AddMediator(typeof(AssemblyMarker).Assembly, typeof(JobRunnerTrain).Assembly)
            )
            .AddTraxJobRunner(options => options.AllowUnsignedRequests())
            .BuildServiceProvider();
        var scope = runner.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var scheduler = scope.ServiceProvider.GetRequiredService<ITraxScheduler>();

        var act = () => scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        (await QueuedForAsync(guarded.Id)).Should().Be(0, "a refused trigger queues nothing");

        _authorization.AllowGuarded = true;
        await scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);
        (await QueuedForAsync(guarded.Id)).Should().Be(1);
    }

    [Test]
    public async Task A_scheduler_resolved_as_its_concrete_type_asks_the_authorization_service_about_every_train()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var open = await SeedManifestAsync(typeof(IOpenTrain));
        var scope = _serviceProvider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var scheduler = scope.ServiceProvider.GetRequiredService<TraxScheduler>();

        var guardedTrigger = () =>
            scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);
        await guardedTrigger.Should().ThrowAsync<UnauthorizedAccessException>();
        (await QueuedForAsync(guarded.Id)).Should().Be(0, "a refused trigger queues nothing");

        _authorization.RefuseEverything = true;
        var openTrigger = () => scheduler.TriggerAsync(open.ExternalId, CancellationToken.None);
        await openTrigger
            .Should()
            .ThrowAsync<UnauthorizedAccessException>(
                "the service is asked about a train with no [TraxAuthorize] as well"
            );
        (await QueuedForAsync(open.Id)).Should().Be(0);

        _authorization.RefuseEverything = false;
        _authorization.AllowGuarded = true;
        await scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);
        await scheduler.TriggerAsync(open.ExternalId, CancellationToken.None);
        (await QueuedForAsync(guarded.Id)).Should().Be(1);
        (await QueuedForAsync(open.Id)).Should().Be(1);
    }

    [Test]
    public async Task A_scheduler_resolved_as_its_concrete_type_on_a_host_with_no_authorization_service_refuses_a_guarded_train()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var open = await SeedManifestAsync(typeof(IOpenTrain));
        await using var host = new ServiceCollection()
            .AddLogging(x => x.SetMinimumLevel(LogLevel.Warning))
            .AddTrax(trax =>
                trax.AddEffects(effects => effects.UsePostgres(TestPostgres.ConnectionString))
                    .AddMediator(mediator =>
                        mediator
                            .ScanAssemblies(
                                typeof(AssemblyMarker).Assembly,
                                typeof(JobRunnerTrain).Assembly
                            )
                            .AllowMissingAuthorizationService()
                    )
                    .AddScheduler(scheduler => scheduler.UseInMemoryWorkers())
            )
            .BuildServiceProvider();
        var scope = host.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var scheduler = scope.ServiceProvider.GetRequiredService<TraxScheduler>();

        var act = () => scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);

        await act.Should()
            .ThrowAsync<TrainAuthorizationNotConfiguredException>(
                "an unknown caller is not let past [TraxAuthorize] by the host's opt-out"
            );
        (await QueuedForAsync(guarded.Id)).Should().Be(0, "a refused trigger queues nothing");

        await scheduler.TriggerAsync(open.ExternalId, CancellationToken.None);
        (await QueuedForAsync(open.Id)).Should().Be(1, "nothing on the host refuses it");
    }

    [Test]
    public async Task A_concrete_scheduler_group_trigger_leaves_a_guarded_member()
    {
        var group = await SeedGroupAsync();
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain), group);
        var open = await SeedManifestAsync(typeof(IOpenTrain), group);
        var scope = _serviceProvider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var scheduler = scope.ServiceProvider.GetRequiredService<TraxScheduler>();

        (await scheduler.TriggerGroupAsync(group.Id, CancellationToken.None)).Should().Be(1);
        (await QueuedForAsync(guarded.Id)).Should().Be(0);
        (await QueuedForAsync(open.Id)).Should().Be(1);

        await ClearQueueAsync();
        _authorization.RefuseEverything = true;
        (await scheduler.TriggerGroupAsync(group.Id, CancellationToken.None)).Should().Be(0);
        (await QueuedForAsync(open.Id)).Should().Be(0, "the service refused the open train too");
    }

    [Test]
    public async Task A_concrete_scheduler_dead_letter_requeue_refuses_a_guarded_train()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var open = await SeedManifestAsync(typeof(IOpenTrain));
        var single = await SeedDeadLetterAsync(guarded);
        var refused = await SeedDeadLetterAsync(guarded);
        var requeued = await SeedDeadLetterAsync(open);
        var scope = _serviceProvider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var scheduler = scope.ServiceProvider.GetRequiredService<TraxScheduler>();

        var act = () => scheduler.RequeueDeadLetterAsync(single, CancellationToken.None);
        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        (await StatusOfAsync(single)).Should().Be(DeadLetterStatus.AwaitingIntervention);

        var result = await scheduler.RequeueDeadLettersAsync(
            [refused, requeued],
            CancellationToken.None
        );
        result.Count.Should().Be(1, result.Message);
        (await StatusOfAsync(refused)).Should().Be(DeadLetterStatus.AwaitingIntervention);
        (await StatusOfAsync(requeued)).Should().Be(DeadLetterStatus.Retried);
    }

    [Test]
    public async Task A_concrete_scheduler_under_a_grant_runs_what_it_permits_and_refuses_a_train_it_cannot_find()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var unknown = await SeedManifestAsync(
            typeof(SharedInputTypeDispatchTests.IUnregisteredSharedInputTrain)
        );
        _authorization.AllowGuarded = true;
        var grant = await TrainAuthorizationGrant.CaptureAsync(_scope.ServiceProvider);
        var scope = _serviceProvider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var scheduler = scope.ServiceProvider.GetRequiredService<TraxScheduler>();

        using (grant.Apply())
        {
            await scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);

            var act = () => scheduler.TriggerAsync(unknown.ExternalId, CancellationToken.None);
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }

        (await QueuedForAsync(guarded.Id)).Should().Be(1, "the grant permits the guarded train");
        (await QueuedForAsync(unknown.Id)).Should().Be(0, "a grant cannot vouch for it");
    }

    [Test]
    public async Task A_scheduler_built_without_discovery_refuses_every_train_under_a_grant()
    {
        var open = await SeedManifestAsync(typeof(IOpenTrain));
        var grant = await TrainAuthorizationGrant.CaptureAsync(_scope.ServiceProvider);
        var services = _serviceProvider.NotNull();
        var scheduler = new TraxScheduler(
            services.GetRequiredService<IDataContextProviderFactory>(),
            services.GetRequiredService<Trax.Mediator.Services.TrainRegistry.ITrainRegistry>(),
            services.GetRequiredService<ICancellationRegistry>(),
            NullLogger<TraxScheduler>.Instance
        );

        using (grant.Apply())
        {
            var act = () => scheduler.TriggerAsync(open.ExternalId, CancellationToken.None);
            await act.Should()
                .ThrowAsync<UnauthorizedAccessException>(
                    "without the discovery service the grant has no train to decide on"
                );
        }
        (await QueuedForAsync(open.Id)).Should().Be(0);

        await scheduler.TriggerAsync(open.ExternalId, CancellationToken.None);
        (await QueuedForAsync(open.Id)).Should().Be(1, "outside a grant it checks nothing");
    }

    [Test]
    public async Task A_batch_trigger_skips_the_manifests_whose_train_the_caller_may_not_run()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var open = await SeedManifestAsync(typeof(IOpenTrain));

        var result = await Operations.TriggerManifestsAsync(
            [guarded.Id, open.Id],
            askAfresh: false,
            CancellationToken.None
        );

        result.Success.Should().BeTrue(result.Message);
        result.Queued.Should().Be(1);
        result.Skipped.Should().Be(1);
        result
            .Notes.Should()
            .ContainSingle(n =>
                n.Id == guarded.Id && n.Message == OperationsService.CallerMayNotRunTrainNote
            );
        result.Message.Should().Contain("may not run");
        (await QueuedForAsync(guarded.Id)).Should().Be(0);
        (await QueuedForAsync(open.Id)).Should().Be(1);
    }

    [Test]
    public async Task A_group_trigger_leaves_the_members_whose_train_the_caller_may_not_run()
    {
        var group = await SeedGroupAsync();
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain), group);
        var open = await SeedManifestAsync(typeof(IOpenTrain), group);

        var batch = await Operations.TriggerManifestGroupsAsync([group.Id], CancellationToken.None);
        batch.Queued.Should().Be(1, batch.Message);
        batch.Notes.Should().ContainSingle(n => n.Message.Contains(guarded.ExternalId));
        (await QueuedForAsync(guarded.Id)).Should().Be(0);
        (await QueuedForAsync(open.Id)).Should().Be(1);

        await ClearQueueAsync();
        (await Scheduler.TriggerGroupAsync(group.Id, CancellationToken.None)).Should().Be(1);
        (await QueuedForAsync(guarded.Id)).Should().Be(0);
    }

    [Test]
    public async Task A_dead_letter_requeue_of_a_train_the_caller_may_not_run_is_refused()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var deadLetter = await SeedDeadLetterAsync(guarded);

        var act = () => Scheduler.RequeueDeadLetterAsync(deadLetter, CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        (await StatusOfAsync(deadLetter)).Should().Be(DeadLetterStatus.AwaitingIntervention);
        (await QueuedForAsync(guarded.Id)).Should().Be(0);
    }

    [Test]
    public async Task A_batch_requeue_leaves_the_dead_letters_whose_train_the_caller_may_not_run()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var open = await SeedManifestAsync(typeof(IOpenTrain));
        var refused = await SeedDeadLetterAsync(guarded);
        var requeued = await SeedDeadLetterAsync(open);

        var result = await Scheduler.RequeueDeadLettersAsync(
            [refused, requeued],
            CancellationToken.None
        );

        result.Count.Should().Be(1, result.Message);
        result.Message.Should().Contain("1 skipped because the caller may not run their train");
        (await StatusOfAsync(refused)).Should().Be(DeadLetterStatus.AwaitingIntervention);
        (await StatusOfAsync(requeued)).Should().Be(DeadLetterStatus.Retried);
    }

    [Test]
    public async Task A_trusted_scope_triggers_as_the_scheduler_itself_does()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var trusted = _scope.ServiceProvider.GetRequiredService<ITrustedExecutionScope>();
        _authorization.HonourTrust = true;

        try
        {
            using (trusted.BeginTrusted("test.host-code"))
                await Scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);
        }
        finally
        {
            _authorization.HonourTrust = false;
        }

        (await QueuedForAsync(guarded.Id)).Should().Be(1);
    }

    [Test]
    public async Task Work_that_outlives_the_request_is_authorized_by_the_grant_captured_from_it()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));

        // Captured while the caller may run the guarded train ...
        _authorization.AllowGuarded = true;
        var grant = await TrainAuthorizationGrant.CaptureAsync(_scope.ServiceProvider);
        grant.Permits(typeof(IGuardedTrain).FullName.NotNull()).Should().BeTrue();

        // ... and applied after the service would no longer say so: the grant decides.
        _authorization.AllowGuarded = false;
        using (grant.Apply())
        {
            var result = await Operations.TriggerManifestsAsync(
                [guarded.Id],
                askAfresh: false,
                CancellationToken.None
            );
            result.Queued.Should().Be(1, result.Message);
        }

        // And a grant that does not permit the train refuses it whatever the service says.
        await ClearQueueAsync();
        var refusing = await TrainAuthorizationGrant.CaptureAsync(_scope.ServiceProvider);
        _authorization.AllowGuarded = true;
        using (refusing.Apply())
        {
            var act = () => Scheduler.TriggerAsync(guarded.ExternalId, CancellationToken.None);
            await act.Should().ThrowAsync<UnauthorizedAccessException>();
        }
    }

    [Test]
    public async Task A_requeue_all_requeues_only_the_trains_its_caller_could_when_it_started()
    {
        var guarded = await SeedManifestAsync(typeof(IGuardedTrain));
        var open = await SeedManifestAsync(typeof(IOpenTrain));
        var refused = await SeedDeadLetterAsync(guarded);
        var requeued = await SeedDeadLetterAsync(open);
        var jobs = new DeadLetterRequeueJobs(
            _serviceProvider.NotNull().GetRequiredService<IServiceScopeFactory>(),
            NullLogger<DeadLetterRequeueJobs>.Instance
        );

        var job = await jobs.StartAsync();
        // The fold runs after the caller's request; the service would allow it by then.
        _authorization.AllowGuarded = true;
        await jobs.Current;

        jobs.Get(job.Id).NotNull().Count.Should().Be(1);
        (await StatusOfAsync(refused)).Should().Be(DeadLetterStatus.AwaitingIntervention);
        (await StatusOfAsync(requeued)).Should().Be(DeadLetterStatus.Retried);
    }

    private async Task<ManifestGroup> SeedGroupAsync() =>
        await TestSetup
            .CreateAndSaveManifestGroup(Db, $"g-{Guid.NewGuid():N}")
            .ConfigureAwait(false);

    private async Task<Manifest> SeedManifestAsync(Type train, ManifestGroup? group = null)
    {
        group ??= await SeedGroupAsync().ConfigureAwait(false);
        var manifest = Manifest.Create(
            new CreateManifest
            {
                Name = train,
                IsEnabled = true,
                ScheduleType = ScheduleType.None,
            }
        );
        manifest.ManifestGroupId = group.Id;
        await Db.Track(manifest).ConfigureAwait(false);
        await Db.SaveChanges(CancellationToken.None).ConfigureAwait(false);
        Db.Reset();
        return manifest;
    }

    private async Task<long> SeedDeadLetterAsync(Manifest manifest)
    {
        var deadLetter = DeadLetter.Create(
            new CreateDeadLetter
            {
                Manifest = manifest,
                Reason = "failed",
                RetryCount = 0,
            },
            TimeProvider.System
        );
        await Db.Track(deadLetter).ConfigureAwait(false);
        await Db.SaveChanges(CancellationToken.None).ConfigureAwait(false);
        Db.Reset();
        return deadLetter.Id;
    }

    private async Task<int> QueuedForAsync(long manifestId)
    {
        Db.Reset();
        return await Db
            .WorkQueues.AsNoTracking()
            .CountAsync(w => w.ManifestId == manifestId && w.Status == WorkQueueStatus.Queued)
            .ConfigureAwait(false);
    }

    private async Task ClearQueueAsync() =>
        await Db.WorkQueues.ExecuteDeleteAsync().ConfigureAwait(false);

    private async Task<DeadLetterStatus> StatusOfAsync(long deadLetter)
    {
        Db.Reset();
        return await Db
            .DeadLetters.AsNoTracking()
            .Where(d => d.Id == deadLetter)
            .Select(d => d.Status)
            .SingleAsync()
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Refuses a train with <c>[TraxAuthorize]</c> unless <see cref="AllowGuarded"/> is set, every
    /// train while <see cref="RefuseEverything"/> is, and
    /// honours a trusted scope only when <see cref="HonourTrust"/> is, as Trax.Api's does.
    /// </summary>
    public sealed class SwitchableAuthorization : ITrainAuthorizationService
    {
        public bool AllowGuarded { get; set; }
        public bool HonourTrust { get; set; }

        /// <summary>Refuses every train, with <c>[TraxAuthorize]</c> or not.</summary>
        public bool RefuseEverything { get; set; }

        public Task AuthorizeAsync(TrainRegistration registration, CancellationToken ct = default)
        {
            if (RefuseEverything)
                throw new UnauthorizedAccessException("Not authorized.");
            if (!registration.HasAuthorizeAttribute || AllowGuarded)
                return Task.CompletedTask;
            if (HonourTrust && new TrustedExecutionScope().IsTrusted)
                return Task.CompletedTask;
            throw new UnauthorizedAccessException("Not authorized.");
        }
    }
}
