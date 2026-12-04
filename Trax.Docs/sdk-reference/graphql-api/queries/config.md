---
title: "operations.config queries"
description: "Reference for operations.config: live scheduler settings, the drain, environment name, Trax version, log levels and persisted-operation access."
type: reference
area: api
surface: graphql
package: Trax.Api.GraphQL
parent: Queries
grand_parent: GraphQL API
nav_order: 7
source:
  - Trax.Api/src/Trax.Api.GraphQL/Queries/ConfigQueries.cs
---

# operations.config queries

`ConfigQueries`, the type behind `operations { config { ... } }`.

The `operations.config` namespace returns the live scheduler runtime settings (the dashboard-editable subset of `SchedulerConfiguration`, `LocalWorkerOptions`, and `MetadataCleanupConfiguration`). The dashboard's **System > Scheduler** page and this query both read from the same in-memory singleton, so they agree. The page saves through the same operations call as `updateScheduler`, sending only the fields the operator changed, and reloads from this snapshot afterwards.

Persistence: settings written via `operations.config.updateScheduler` (or the dashboard) are stored in the singleton-row `trax.scheduler_config` table, only the ones a save names. Every running scheduler applies them to its in-memory singleton at startup and re-reads the row every few seconds, so they survive restarts and reach every scheduler host. A setting never saved keeps each host's configured value. See [config](/docs/sdk-reference/graphql-api/mutations/config) for which fields a save stores.

## scheduler

```graphql
query {
  operations {
    config {
      scheduler {
        manifestManagerEnabled
        jobDispatcherEnabled
        manifestManagerPollingInterval
        jobDispatcherPollingInterval
        maxActiveJobs
        defaultMaxRetries
        failureCountWindow
        defaultRetryDelay
        retryBackoffMultiplier
        maxRetryDelay
        defaultJobTimeout
        stalePendingTimeout
        recoverStuckJobsOnStartup
        deadLetterRetentionPeriod
        autoPurgeDeadLetters
        localWorkerCount
        metadataCleanupInterval
        metadataCleanupRetention
      }
    }
  }
}
```

**Returns**: `SchedulerConfigSnapshot`.

## drain

Whether the hosts sharing the database are drained, until when and by whom, and the work a drain
waits on. The console's scheduler page reads the same `IOperationsService.GetDrainAsync`. See
[TraxDrain](/docs/sdk-reference/configuration/trax-drain) for what a drain stops and how a deploy
uses it.

```graphql
query {
  operations {
    config {
      drain {
        drained
        until
        startedAt
        startedBy
        busy { kind id name state since host }
        busyTotal
      }
    }
  }
}
```

**Returns**: `DrainStatus!`.

| Field | Type | Description |
|-------|------|-------------|
| `drained` | `Boolean!` | Whether a drain is in force now. A drain whose time has passed is not |
| `until` | `DateTime` | When the drain lapses, in UTC; null when none is in force |
| `startedAt` | `DateTime` | When it was set; null when none is in force |
| `startedBy` | `String` | `deploy` for a drain a deploy set, or the caller who set it from the console or `drain`; null when none is in force |
| `busy` | `[DrainBusyWork!]!` | At most 50 items, runs first. Read whether or not a drain is in force, so an operator sees what one would wait on |
| `busyTotal` | `Int!` | How many items are busy in all, past the 50 listed |

Each `DrainBusyWork` has `kind` (`run` or `instance`), `id` (a run's id, or an instance's machine
and id joined by `/`), `name` (the train or the machine), `state`, `since` (when the run started, or
when the instance was last written) and `host` (the host a run is on, when it records one).

A run is busy while it is Pending or InProgress, except a Pending run whose job still waits in the
queue unclaimed (the next hosts run it) and the scheduler's own trains. A state-machine instance is
busy while an effect is in flight on it, or while the run it invoked is busy.

## environmentName, version and logLevels

The API host's environment, the Trax version it runs, and the level each configured log category
filters at, which the dashboard shows as its environment badge, its footer and on its server
settings page.

```graphql
query {
  operations {
    config {
      environmentName
      version
      logLevels { category level configuredLevel overridden }
    }
  }
}
```

`environmentName` is `IHostEnvironment.EnvironmentName` (`String!`).

`version` (`String!`) is the version of Trax serving the API, such as `1.46.0`: the Trax.Api.GraphQL
package's version without its build metadata, and what the operations console's footer shows. It
says which Trax release the host runs, not the host application's own
version, which Trax does not know.

`logLevels` is `[LogLevelSetting!]!`, one per category configured under `Logging:LogLevel` (and per
category changed at runtime since), `Default` first and the rest by category; empty when the host
configures none. It reads through `ILogLevelService` in Trax.Scheduler, the service the dashboard's
server settings call, so it includes a change made with
[`setLogLevels`](/docs/sdk-reference/graphql-api/mutations/config#setloglevels) or from the dashboard. Only
that section is read, so no other configuration value (a connection string, a secret) is reachable
from here. All three describe the API process, not the scheduler or worker processes.

### LogLevelSetting fields

| Field | Type | Description |
|-------|------|-------------|
| `category` | `String!` | The logging category, `Default` for the level every other category falls back to |
| `level` | `String!` | The level its loggers filter at now, by `LogLevel` name (`Trace` ... `None`): a level set at runtime when there is one, otherwise the configured one, `Information` when the configured value is not a level |
| `configuredLevel` | `String` | The value configured under `Logging:LogLevel`, as written; null when the category is not configured there |
| `overridden` | `Boolean!` | Whether a level was set at runtime, so `level` is not the configured one. It lasts until the process restarts |

A host that does not call `AddScheduler` registers no `ILogLevelService`: there `logLevels` reads
the configured section as written, with `overridden` always `false`, and `setLogLevels` refuses.

### SchedulerConfigSnapshot fields

| Field | Type | Description |
|-------|------|-------------|
| `manifestManagerEnabled` | `Boolean!` | Whether the manifest manager polling service runs |
| `jobDispatcherEnabled` | `Boolean!` | Whether the job dispatcher polling service runs |
| `manifestManagerPollingInterval` | `TimeSpan!` | How often the manifest manager polls |
| `jobDispatcherPollingInterval` | `TimeSpan!` | How often the job dispatcher polls |
| `maxActiveJobs` | `Int` | Global concurrency cap. Null means no cap |
| `defaultMaxRetries` | `Int!` | Default retry budget for new manifests |
| `failureCountWindow` | `TimeSpan!` | How far back failed runs count toward retry backoff and `MaxRetries` |
| `defaultRetryDelay` | `TimeSpan!` | First-retry delay |
| `retryBackoffMultiplier` | `Float!` | Exponential backoff factor |
| `maxRetryDelay` | `TimeSpan!` | Upper bound on backoff |
| `defaultJobTimeout` | `TimeSpan!` | Default per-execution timeout |
| `stalePendingTimeout` | `TimeSpan!` | When pending entries are reaped |
| `recoverStuckJobsOnStartup` | `Boolean!` | Whether stuck-job recovery runs on startup |
| `deadLetterRetentionPeriod` | `TimeSpan!` | How long resolved dead letters are kept before purging |
| `autoPurgeDeadLetters` | `Boolean!` | Whether the dead letter cleanup service runs |
| `localWorkerCount` | `Int` | In-process worker thread count. Null when the scheduler runs no local worker pool (no database provider, or a replaced job submitter). Local workers are on by default with a database provider; [ConfigureLocalWorkers](/docs/sdk-reference/scheduler-api/configure-local-workers) tunes them |
| `metadataCleanupInterval` | `TimeSpan` | Metadata cleanup poll interval. Null when cleanup is not configured |
| `metadataCleanupRetention` | `TimeSpan` | How long completed metadata is kept. Null when cleanup is not configured |

## canManagePersistedOperations

Whether the caller may manage [persisted operations](/docs/api/persisted-operations) on this host
(`Boolean!`): the host serves the `persistedOperations` root, which takes `UsePersistedOperations`
with [`GateManagement`](/docs/sdk-reference/persisted-operations/use-persisted-operations), and the
caller meets that gate. The operations console reads it to decide whether to show its API admin
pages.

```graphql
query {
  operations {
    config {
      canManagePersistedOperations
    }
  }
}
```

It is `false` on a host without persisted operations, on one that declares no management gate, and
for a caller the gate refuses, so every host answers it without an error, where selecting
`persistedOperations` would fail validation on a host that does not serve it. The gate is evaluated
as [IPersistedOperationsManagementGate](/docs/sdk-reference/persisted-operations/i-persisted-operations-service#ipersistedoperationsmanagementgate)
evaluates it, which admits the callers the `persistedOperations` fields admit. Like the rest of
`operations.config` it sits behind the operations gate.

## See also

- [Queries](/docs/sdk-reference/graphql-api/queries)
- [operations.config mutations](/docs/sdk-reference/graphql-api/mutations/config)
