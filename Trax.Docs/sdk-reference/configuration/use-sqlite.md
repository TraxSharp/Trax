---
title: UseSqlite
description: "Reference for UseSqlite, the SQLite data provider: the startup migration, WAL mode, how it stores enums and JSON, and the services it registers."
type: reference
area: data
parent: Configuration
grand_parent: SDK Reference
nav_order: 13
package: Trax.Effect.Data.Sqlite
namespace:
  - Trax.Effect.Data.Sqlite.Extensions
  - Trax.Effect.Data.Sqlite.Utils
source:
  - Trax.Effect/src/Trax.Effect.Data.Sqlite/Extensions/ServiceExtensions.cs
  - Trax.Effect/src/Trax.Effect.Data.Sqlite/Utils/DatabaseMigrator.cs
---

# UseSqlite

The SQLite data provider. Persists the `trax` tables in a SQLite database file, migrates its schema on startup and
switches the database to WAL mode.

## Signature

```csharp fragment
public static TraxEffectBuilderWithData UseSqlite(
    this TraxEffectBuilder configurationBuilder,
    string connectionString
)
```

## Parameters

| Parameter | Type | Description |
|-----------|------|-------------|
| `connectionString` | `string` | The SQLite connection string, such as `"Data Source=trax.db"` |

## Returns

`TraxEffectBuilderWithData`, which carries the methods that need a data provider. See
[AddEffects](/docs/sdk-reference/configuration/add-effects#traxeffectbuilderwithdata).

## Behavior

`UseSqlite` runs, in order, before it registers anything: the creation of a missing database file (below), the migration (unless
[SkipMigrations](/docs/sdk-reference/configuration/skip-migrations) was called earlier in the chain), then
`PRAGMA journal_mode=WAL`. A process started with `--trax-export-client <path>` skips both and opens no database,
and registers a hosted service that refuses to start the host if it serves anyway (see
[Client manifest](/docs/sdk-reference/statemachine-api/client-manifest#behavior)). It sets `HasDataProvider` and
`HasDatabaseProvider`, so the scheduler runs its full, database-backed services on it, as on Postgres.

- Enums are stored as their integers, EF Core's default for SQLite, and JSON as `TEXT`. Raw SQL compares an enum
  column to an integer, such as `0` for `TrainState.Pending`. `TrainState`, `WorkQueueStatus` and `FailureClass`,
  which Trax's own SQLite SQL depends on, pin their values.
- Writes are serialized at the file. There are no advisory locks or `FOR UPDATE SKIP LOCKED`, so dispatch is not
  coordinated across processes sharing one file.
- NUL characters are stored unchanged.
- On Linux and macOS, a database file that does not exist yet is created before anything opens it, with mode
  `0600` (readable and writable by the process's user only), and SQLite gives its `-wal` and `-shm` files the
  database file's mode. Without this SQLite created it with the process's umask, often readable by every account
  on the machine, and the file holds every run's input, output and failure. A file that already exists keeps its
  mode, so a file you created for a service account to share is left as you made it. Nothing is created for an
  in-memory database (`:memory:`, `Mode=Memory`), a `file:` URI, a `|DataDirectory|` path, a connection whose
  `Mode` is not `ReadWriteCreate`, or a directory that does not exist, and nothing is done on Windows.

### DatabaseMigrator

`Trax.Effect.Data.Sqlite.Utils.DatabaseMigrator` applies the embedded SQLite scripts.

| Member | Description |
|--------|-------------|
| `Migrate(connectionString)` | Applies every script not yet in the DbUp journal, in name order. Runs synchronously and returns a completed task. The failing script's exception is rethrown unchanged. |
| `Migrate(connectionString, logger)` | The same, and logs the failing script's exception to `logger` at error before rethrowing it. |
| `CreateEngineWithEmbeddedScripts(connectionString)` | The DbUp `UpgradeEngine` over the embedded scripts. |

Each script runs in its own transaction together with its journal row, so a script that fails partway leaves nothing
behind and runs again cleanly at the next start.

### Registered services

| Service | Lifetime | Role |
|---------|----------|------|
| `IDbContextFactory<SqliteContext>` | Singleton | Creates Trax's EF Core context over the file |
| [IDataContext](/docs/sdk-reference/configuration/i-data-context) | Scoped | A context from the factory |
| `IDataContextProviderFactory` | Singleton | The SQLite data context provider factory, registered as a non-toggleable effect |
| [ISqlDialect](/docs/sdk-reference/configuration/i-sql-dialect) | Singleton | The SQLite dialect |
| [IQueuedWorkListener](/docs/sdk-reference/configuration/i-queued-work-listener) | Singleton | An in-process signal raised when a save through one of these contexts commits queued work |
| `ICheckpointRows` | Singleton, if none is registered | The rows checkpoints are stored in |
| `IHostedService` (`HostHeartbeatService`) | Singleton | Writes this host's row in `trax.host_heartbeat` at start and every 15 seconds. See [Host Tracking](/docs/sdk-reference/configuration/host-tracking#heartbeat). |
| `TimeProvider` | Singleton, if none is registered | `TimeProvider.System`, the clock every Trax service reads, as [AddTrax](/docs/sdk-reference/configuration/add-trax#registered-services) registers it |
| `ITraxFeatureDbConfigurator` | Singleton | A `DelegateFeatureDbConfigurator` that points a feature's own `DbContext` at the same file (`UseSqlite`) |

## Example

```csharp compile
services.AddTrax(trax => trax
    .AddEffects(effects => effects
        .UseSqlite("Data Source=trax.db")
        .AddDataContextLogging()
    )
    .AddMediator(typeof(IShipOrderTrain).Assembly)
    .AddScheduler()
);
```

## See also

- [SQLite and Postgres](/docs/effect/sqlite-and-postgres), how the two providers differ
- [UsePostgres](/docs/sdk-reference/configuration/use-postgres), [UseInMemory](/docs/sdk-reference/configuration/use-in-memory)
- [Data Persistence](/docs/effect/effect-providers/data-persistence)
