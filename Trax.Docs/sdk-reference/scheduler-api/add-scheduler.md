---
title: AddScheduler
description: "Reference for AddScheduler and SchedulerConfigurationBuilder: execution backends, global options and their value ranges, and startup schedules."
type: reference
area: scheduling
parent: Scheduler API
grand_parent: SDK Reference
nav_order: 2
package: Trax.Scheduler
namespace:
  - Trax.Scheduler.Extensions
  - Trax.Scheduler.Configuration
source:
  - Trax.Scheduler/src/Trax.Scheduler/Extensions/SchedulerExtensions.cs
  - Trax.Scheduler/src/Trax.Scheduler/Extensions/SchedulerBuilderOrderExtensions.cs
  - Trax.Scheduler/src/Trax.Scheduler/Configuration/SchedulerConfigurationBuilder/SchedulerConfigurationBuilder.cs
  - Trax.Scheduler/src/Trax.Scheduler/Configuration/SchedulerConfigurationBuilder/RoutedSubmitterRegistration.cs
  - Trax.Scheduler/src/Trax.Scheduler/Configuration/SchedulerConfigurationBuilder/SchedulerConfigurationBuilder.Settings.cs
  - Trax.Scheduler/src/Trax.Scheduler/Configuration/SchedulerConfigurationBuilder/SchedulerConfigurationBuilder.Workers.cs
  - Trax.Scheduler/src/Trax.Scheduler/Configuration/SchedulerConfiguration.cs
---

# AddScheduler

Adds the scheduler, through `SchedulerExtensions`. It registers `ITraxScheduler`, the background polling service, and all scheduler infrastructure, including the services the dashboard and the GraphQL API share: [IOperationsService](/docs/sdk-reference/scheduler-api/i-operations-service), [IEffectSettingsService](/docs/sdk-reference/scheduler-api/i-effect-settings-service), [ILogLevelService](/docs/sdk-reference/scheduler-api/i-log-level-service) and [IDeadLetterRequeueJobs](/docs/sdk-reference/scheduler-api/i-dead-letter-requeue-jobs). Its `configure` callback receives a `SchedulerConfigurationBuilder` for global options, execution backends and startup schedules.

## Signature

```csharp fragment
public static TraxBuilderWithMediator AddScheduler(
    this TraxBuilderWithMediator builder,
    Func<SchedulerConfigurationBuilder, SchedulerConfigurationBuilder> configure
)

public static TraxBuilderWithMediator AddScheduler(
    this TraxBuilderWithMediator builder
)
```

## Parameters

| Parameter | Type | Description |
|-----------|------|-------------|
| `configure` | `Func<SchedulerConfigurationBuilder, SchedulerConfigurationBuilder>` | Receives the scheduler builder and returns it after configuring options, execution backends and schedules. The overload without it is `AddScheduler(scheduler => scheduler)` |

### SchedulerConfigurationBuilder

The methods of the builder `configure` receives.

#### Execution backend

| Method | Description |
|--------|-------------|
| [ConfigureLocalWorkers](/docs/sdk-reference/scheduler-api/configure-local-workers) | Customizes the built-in PostgreSQL local workers (enabled by default with Postgres) |
| [UseRemoteWorkers](/docs/sdk-reference/scheduler-api/use-remote-workers) | Routes specific trains to a remote HTTP endpoint for execution |
| [UseSqsWorkers](/docs/sdk-reference/scheduler-api/use-sqs-workers) | Routes specific trains to an Amazon SQS queue for execution (`Trax.Scheduler.Sqs`) |
| [UseLambdaWorkers](/docs/sdk-reference/scheduler-api/use-lambda-workers) | Routes specific trains to an AWS Lambda function (`Trax.Scheduler.Lambda`) |
| [UseLambdaRun](/docs/sdk-reference/scheduler-api/use-lambda-run) | Offloads synchronous `run` execution to an AWS Lambda function (`Trax.Scheduler.Lambda`) |
| [UseRemoteRun](/docs/sdk-reference/scheduler-api/use-remote-run) | Offloads synchronous `run` execution to a remote endpoint (blocks until complete) |
| `QueueForWorkers()` | Writes every job to `background_job` for [standalone workers](/docs/sdk-reference/scheduler-api/add-trax-worker) and runs none in this process: the database submitter is registered and no `LocalWorkerService` starts. Refuses to build without `UsePostgres()` or `UseSqlite()` |
| `OverrideSubmitter(Action<IServiceCollection>)` | Registers the job submitter yourself, in place of the default. With it no `LocalWorkerService` starts |

#### Global options

| Method | Parameter | Default | Description |
|--------|-----------|---------|-------------|
| `PollingInterval(TimeSpan)` | interval | see the two below | Shorthand that sets both `ManifestManagerPollingInterval` and `JobDispatcherPollingInterval` to the same value. 1 second to 30 days |
| `ManifestManagerPollingInterval(TimeSpan)` | interval | 5 seconds | How often the ManifestManager evaluates manifests and writes to the work queue. 1 second to 30 days |
| `JobDispatcherPollingInterval(TimeSpan)` | interval | 2 seconds | How often the JobDispatcher reads from the work queue and dispatches to the job submitter. 1 second to 30 days; a shorter value refuses to start |
| `SchedulerLivenessThreshold(TimeSpan)` | threshold | max(JobDispatcherPollingInterval * 10, 30s) | How long the dispatcher may go without completing a cycle before [`AddTraxSchedulerLiveness()`](/docs/scheduler/health-and-liveness) reports unhealthy |
| `MaxConcurrentDispatch(int)` | maxConcurrent | 1 | Max entries dispatched concurrently per polling cycle. Increase when using `UseRemoteWorkers` to avoid sequential HTTP blocking. See [Parallel Dispatch](/docs/scheduler/admin-trains/job-dispatcher#parallel-dispatch) |
| `MaxDispatchAttempts(int)` | maxAttempts | 5 | Max dispatch attempts before permanently failing a work queue entry. When a job was not delivered, the entry is requeued after a backoff (5 s, doubling, up to 5 min), and that attempt's run does not count toward `MaxRetries`; a job a runner already started is never requeued. Set to 0 to disable requeuing (fail immediately). See [Dispatch failures](/docs/scheduler/admin-trains/job-dispatcher#dispatch-failures) |
| `MaxActiveJobs(int?)` | maxJobs | 10 | Max concurrent active jobs (Pending + InProgress) globally. `null` = unlimited. Approximate: each dispatching host counts on its own, so N hosts can reach N times the limit. Per-group limits can also be set from the dashboard on each ManifestGroup |
| `MaxQueuedJobsPerCycle(int?)` | limit | 100 | Max queued work queue entries loaded per JobDispatcher cycle. Prevents unbounded memory usage when the queue is large. `null` = unlimited. Provides headroom beyond `MaxActiveJobs` for per-group limit skipping |
| `MaxWorkQueueEntriesPerCycle(int?)` | limit | 200 | Max work queue entries created per ManifestManager cycle, distributed fairly across manifest groups (`limit / numGroups` per group, overflow to higher-priority groups). Prevents a single large group from starving smaller groups. `null` = unlimited |
| `ExcludeFromMaxActiveJobs<TTrain>()` | _(none)_ | _(none)_ | Excludes a train type from the MaxActiveJobs count |
| `DefaultMaxRetries(int)` | maxRetries | 3 | Retries after the first run before dead-lettering (the default allows four attempts), for new manifests that don't set `MaxRetries`. An existing manifest keeps its stored value at a re-seed, so a change (in code or at runtime) applies only to manifests created after it; state `MaxRetries` on a manifest to have its code value written at every start |
| `FailureCountWindow(TimeSpan)` | window | 24 hours | How far back a manifest's failed runs count toward its retry backoff and its `MaxRetries`. A failure older than the window no longer lengthens a retry's delay or counts toward a dead letter. A manifest that states `FailureWindow` uses its own window instead. Throws `ArgumentOutOfRangeException` unless between one second and ten years. Readable and patchable at runtime through `IOperationsService`, the `updateScheduler` mutation and the dashboard's **System > Scheduler** page (**Failure count window**, under **Retry**), and stored in the settings row like the other runtime settings, so a saved value reaches every scheduler (see below) |
| `FastInDevelopment()` | _(none)_ | _(none)_ | In a host whose `IHostEnvironment`, registered when it is called, is Development: `DefaultRetryDelay` 5 seconds, `MaxRetryDelay` 30 seconds, `DefaultJobTimeout` 30 seconds and `StaleInProgressTimeout` 1 minute, so retries and stuck runs can be watched. Anywhere else, or with no environment registered, it changes nothing. A later call to one of the four overrides its value |
| `DefaultRetryDelay(TimeSpan)` | delay | 5 minutes | Base delay between retries. Applies only when the manifest's latest finished run failed; the run after a success or a cancel goes on time |
| `RetryBackoffMultiplier(double)` | multiplier | 2.0 | Exponential backoff multiplier. Set to 1.0 for constant delay |
| `MaxRetryDelay(TimeSpan)` | maxDelay | 1 hour | Caps retry delay to prevent unbounded growth |
| `DefaultJobTimeout(TimeSpan)` | timeout | 20 minutes | Timeout after which a run is cancelled when its manifest sets no `Timeout`. Applies only to runs a scheduler dispatched (a manifest, a work queue entry or a local-worker job) and to trains nested in them; a train run directly on the train bus is not bounded by it. See [Timeout Enforcement](/docs/scheduler/scheduling-options#timeout-enforcement) |
| `DefaultMisfirePolicy(MisfirePolicy)` | policy | `FireOnceNow` | Default [misfire policy](/docs/scheduler/scheduling-options#misfire-policies) for manifests that don't specify one. A runtime change applies to manifests seeded after it |
| `DefaultMisfireThreshold(TimeSpan)` | threshold | 60 seconds | Grace period before misfire policies take effect. If a manifest is overdue by less than this, it fires normally |
| `RecoverStuckJobsOnStartup(bool)` | recover | `true` | Whether to auto-recover stuck jobs on startup |
| `DeadLetterRetentionPeriod(TimeSpan)` | retention | 30 days | How long a resolved dead letter is kept before the automatic purge deletes it. When code states it and a saved setting does too, the longer of the two applies. Unstated, a saved value replaces the default |
| `AutoPurgeDeadLetters(bool purge = true)` | purge | `true` | Whether resolved dead letters past the retention period are deleted automatically. Read on every purge run, so it can also be changed at runtime. A saved `false` turns the purge off, but a saved `true` does not turn on a purge that code turned off: the purge runs only when both allow it, Unstated, a saved value replaces the default |
| `StalePendingTimeout(TimeSpan)` | timeout | 20 minutes | Timeout after which a Pending job that was never picked up is automatically failed |
| `StaleInProgressTimeout(TimeSpan)` | timeout | 60 minutes | Timeout after which an InProgress job that never completed is automatically failed. Acts as a safety net for hard crashes (Lambda kills, OOM) where FinishServiceTrain never runs. Should be longer than `DefaultJobTimeout` to allow cooperative cancellation to propagate first. A run whose own timeout (its root run's manifest `Timeout`, or a longer `DefaultJobTimeout`) is longer is failed only at that timeout plus the same grace (`StaleInProgressTimeout - DefaultJobTimeout`) |
| `StaleStagedEntryTimeout(TimeSpan)` | timeout | 10 minutes | How long a work queue entry staged by a train with `DeferQueuePromotion` may stay unconfirmed before the ManifestManager resolves it. An entry still unconfirmed after this long belongs to a process that stopped between the two commits. Keep it well above the slowest `OnQueue` hook, because an entry resolved while its hook is still running is resolved wrongly. The sweep runs in the ManifestManager, so nothing resolves stale entries while `ManifestManagerEnabled` is false |
| `PromoteStaleStagedEntries(bool promote = true)` | `promote` | off (cancel) | Promotes stale unconfirmed entries instead of cancelling them. Cancelling is the default because nothing recorded tells a hook that succeeded from one that never ran or one that rejected the mutation. Opt in only when every deferring train's chain re-checks what its hook checked and every hook is idempotent. `Trax.Docs/adr/0018` records why |
| `PruneOrphanedManifests(bool)` | prune | `true` | Whether to [delete manifests](/docs/scheduler/orphan-manifest-cleanup) from the database that are no longer defined in the startup configuration. Disable if you create manifests dynamically at runtime via `ITraxScheduler`. Only manifests this application owns (`IHostEnvironment.ApplicationName`, else the entry assembly's name) are pruned; another application's, and ones with no owner (written by an earlier version), never are. A host that declares no manifests, or has no application name, prunes nothing, and a manifest with a pending or running run is kept until the run finishes |
| `DependentPriorityBoost(int)` | boost | 16 | Priority boost added to dependent train work queue entries at dispatch time. Range: 0-31. Dependent trains are dispatched before non-dependent ones by default |

#### Startup schedules

| Method | Description |
|--------|-------------|
| [Schedule](/docs/sdk-reference/scheduler-api/schedule) | Schedules a single recurring train (seeded on startup) |
| [ScheduleMany](/docs/sdk-reference/scheduler-api/schedule-many) | Batch-schedules manifests from a collection |
| [ScheduleOnce](/docs/scheduler/delayed-jobs#startup-configuration-builder-pattern) | Schedules a one-off that runs once after a delay from startup, then disables itself |
| [ThenInclude / Include / ThenIncludeMany / IncludeMany](/docs/sdk-reference/scheduler-api/dependent-scheduling) | Schedules dependent trains: `ThenInclude` parents from the previous call, `Include` from the last `Schedule`; `.Dormant()` makes one that runs only when its parent activates it |
| [AddMetadataCleanup](/docs/sdk-reference/scheduler-api/add-metadata-cleanup) | Changes the automatic metadata purging a database provider turns on |


#### Extension points

Hidden from completion; the transport packages call them.

| Member | Description |
|--------|-------------|
| `AddRoutedSubmitter(RoutedSubmitterRegistration)` | Adds a submitter backend with its routing, as `UseSqsWorkers` and `UseLambdaWorkers` do |
| `SetRemoteRunRegistration(Action<IServiceCollection>)` | Replaces the default `LocalRunExecutor` registration, as `UseLambdaRun` does |
| `ServiceCollection` | The service collection the scheduler registers into |

`RoutedSubmitterRegistration` is a record of `Routing` (the `SubmitterRouting` the call built),
`SubmitterType` (the `IJobSubmitter` type), `Register` (the call's service registrations),
`CreateSubmitter` (an optional factory that builds the submitter per dispatch, with the call's own
options and client) and `Description` (the endpoint named in a routing conflict).

## Returns

`TraxBuilderWithMediator`, for continued fluent chaining.

## Behavior

### Stored settings

The settings the dashboard's **System > Scheduler** page and the [`updateScheduler`](/docs/sdk-reference/graphql-api/mutations/config) mutation edit (the enable switches, polling intervals, `MaxActiveJobs`, retry, timeout, failure-count window and dead-letter settings, the local worker count and the metadata cleanup interval and retention) are stored in `trax.scheduler_config`. A save stores only the settings it names (a scheduler host leaves out a field equal to the value it runs with; a host that does not run the scheduler stores every field it sends; the dashboard sends only the fields the operator changed), and any host can make one, the first included, including an API-only one. Every running scheduler applies the stored values over these builder values at startup and re-reads the row every few seconds, so a saved change reaches all of them without a restart; the local worker count is the exception and applies when the worker pool next starts. A setting no save has named is not stored, so each host keeps its builder value for it. A stored value takes precedence over the builder value until it is changed or the row is deleted, and the scheduler logs a warning when one replaces a different builder value; `AutoPurgeDeadLetters` and `DeadLetterRetentionPeriod` fail closed instead (see their rows). A scheduler that cannot read the row at startup runs with the builder values and applies the row at its first successful read. See [scheduler ADR 0010](https://github.com/TraxSharp/Trax/blob/main/Trax.Scheduler/docs/adr/0010-a-settings-save-writes-only-what-it-names-and-every-scheduler-applies-it.md).

### Value Ranges

`AddScheduler` checks every duration and count it is given when the scheduler is built, against the same ranges a runtime change through the dashboard or `updateScheduler` is held to. A value outside its range fails the build with an `InvalidOperationException` that lists every problem at once, each named by the method (or options property) that set it.

`FailureCountWindow` is checked earlier, at the call: it throws `ArgumentOutOfRangeException` unless the window is between one second and ten years.

| Setting | Range |
|---------|-------|
| `PollingInterval`, `ManifestManagerPollingInterval`, `JobDispatcherPollingInterval`, metadata cleanup `CleanupInterval` | 1 second to 30 days |
| `DefaultJobTimeout`, `StalePendingTimeout`, `StaleInProgressTimeout`, `StaleStagedEntryTimeout`, `SchedulerLivenessThreshold`, metadata cleanup `RetentionPeriod` and each per-train retention, local worker `VisibilityTimeout` | 1 second to 10 years |
| `DeadLetterRetentionPeriod`, `DefaultRetryDelay`, `MaxRetryDelay`, `DefaultMisfireThreshold` | 0 to 10 years |
| `DefaultMaxRetries` | 0 or more |
| `MaxActiveJobs`, local worker `BatchSize` | at least 1 when set |
| metadata cleanup `DeleteBatchSize` | 1 to 10,000 when set; null sweeps in batches of 10,000 |
| `RetryBackoffMultiplier` | a finite number, at least 1 |
| local worker `WorkerCount` | 1 to 256 |
| local worker `PollingInterval` | greater than zero, up to 30 days |
| local worker `ShutdownTimeout` | 0 to 30 days |

The polling services never wait less than one second between cycles, whatever interval reaches them. At startup the scheduler also logs a warning when the retry backoff for `DefaultMaxRetries` retries adds up to `FailureCountWindow` or more: the oldest failure would leave the window before the last retry, so a manifest that always fails would retry for ever without being dead-lettered. Lengthen the window, or lower `DefaultMaxRetries`, `DefaultRetryDelay` or `MaxRetryDelay`.

### Remarks

- `AddScheduler` extends `TraxBuilderWithMediator`, the type `AddMediator()` returns, so it compiles only after `AddEffects()` and `AddMediator()`. Called on an earlier stage, it binds to an overload in `SchedulerBuilderOrderExtensions` that is obsolete as an error and says which call comes first.
- `AddScheduler` requires a data provider (`UsePostgres()`, `UseSqlite()` or `UseInMemory()`). If none is configured, `AddScheduler` throws `InvalidOperationException` at build time: `AddScheduler() requires a data provider (UsePostgres(), UseSqlite(), or UseInMemory()).`
- Internal scheduler trains (`ManifestManager`, `InMemoryManifestManager`, `JobDispatcher`, `JobRunner`, `MetadataCleanup`, `DeadLetterCleanup`) are automatically excluded from `MaxActiveJobs`.
- With `UsePostgres()` or `UseSqlite()`, the scheduler purges its own trains' old runs every minute, keeping the last 30 minutes, whether or not you call `AddMetadataCleanup`. The dispatcher and the manifest manager record a run every poll, so without it `trax.metadata` grows by about 60,000 rows a day on an idle host. `AddMetadataCleanup` changes the interval and retention and adds your own trains.
- With `UseInMemory()`, `JobDispatcherPollingService` and `MetadataCleanupPollingService` are not registered. The `ManifestManagerPollingService` runs an `InMemoryManifestManagerTrain` that dispatches jobs inline through the in-memory job submitter.
- The host refuses to start, with an `InvalidOperationException` naming the trains whose chains ask a decider, when it does not register `AddDecisionRecording()`. Such a host could not replay a requeue's recorded decisions, so a requeue that landed on it would fail, `Permanent`; Trax refuses at startup rather than leave that to be found by the first requeue. The check runs before any worker claims work. See [A host that does not record](/docs/effect/decisions#a-host-that-does-not-record).
- Manifests declared via `Schedule`/`ScheduleMany` are not created immediately. They are seeded on application startup by the `SchedulerStartupService`.
- Manifests declared via `Schedule`/`ThenInclude`/`Include` get a ManifestGroup based on their `groupId` parameter (defaults to externalId). Per-group dispatch controls (MaxActiveJobs, Priority, IsEnabled) are configured from the dashboard.
- At build time, the scheduler validates that ManifestGroup dependencies form a DAG (no circular dependencies). If a cycle is detected, `AddScheduler` throws `InvalidOperationException` with the groups involved. See [Dependent Trains: Cycle Detection](/docs/scheduler/dependent-trains#cycle-detection).
- The dead-letter purge checks for expired dead letters every `SchedulerConfiguration.DeadLetterCleanupInterval`, one hour; the builder does not change it.

### Infrastructure types

| Type or member | Description |
|----------------|-------------|
| `IManifestManagerTrain` | The [ManifestManager](/docs/scheduler/admin-trains/manifest-manager) admin train's interface, an `IServiceTrain<Unit, Unit>` |
| `IJobDispatcherTrain` | The [JobDispatcher](/docs/scheduler/admin-trains/job-dispatcher) admin train's interface, an `IServiceTrain<Unit, Unit>` |
| `AdminTrains.ShortNames` | The admin trains' unqualified type names, beside `AdminTrains.Types` and `AdminTrains.FullNames` |
| `DagValidator.TopologicalSort(nodes, edges)` | Kahn's algorithm over the given nodes and `(From, To)` edges; the manifest group cycle check at build time uses it |
| `TopologicalSortResult<TKey>` | Its result: `IsAcyclic`, the sorted order, and `CycleMembers`, the nodes on a cycle |

## Example

```csharp compile
services.AddTrax(trax => trax
    .AddEffects(effects => effects
        .UsePostgres(connectionString)
    )
    .AddMediator(assembly)
    .AddScheduler(scheduler => scheduler
        .ManifestManagerPollingInterval(TimeSpan.FromSeconds(5))
        .JobDispatcherPollingInterval(TimeSpan.FromSeconds(5))
        .MaxActiveJobs(50)
        .DefaultMaxRetries(5)
        .DefaultRetryDelay(TimeSpan.FromMinutes(2))
        .RetryBackoffMultiplier(2.0)
        .MaxRetryDelay(TimeSpan.FromHours(1))
        .DefaultJobTimeout(TimeSpan.FromMinutes(20))
        .DefaultMisfirePolicy(MisfirePolicy.FireOnceNow)
        .DefaultMisfireThreshold(TimeSpan.FromSeconds(60))
        .RecoverStuckJobsOnStartup()
        .DependentPriorityBoost(16)
        .AddMetadataCleanup()
        .Schedule<ISyncTrain>(
            "my-job",
            new SyncInput(),
            Every.Minutes(5),
            options => options
                .Priority(10)
                .Group("my-group"))
    )
);
```

## See also

- [Set up the scheduler](/docs/scheduler/setup)
- [Scheduling options](/docs/scheduler/scheduling-options)
- [Schedule / ScheduleAsync](/docs/sdk-reference/scheduler-api/schedule) and [ITraxScheduler](/docs/sdk-reference/scheduler-api/i-trax-scheduler)
