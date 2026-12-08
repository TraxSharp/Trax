---
title: UsePostgres
description: "Reference for UsePostgres, the PostgreSQL data provider: its overloads, the startup migration, the Npgsql data source and the services it registers."
type: reference
area: data
parent: Configuration
grand_parent: SDK Reference
nav_order: 10
package: Trax.Effect.Data.Postgres
namespace:
  - Trax.Effect.Data.Postgres.Extensions
  - Trax.Effect.Data.Postgres.Utils
source:
  - Trax.Effect/src/Trax.Effect.Data.Postgres/Extensions/ServiceExtensions.cs
  - Trax.Effect/src/Trax.Effect.Data.Postgres/Extensions/ModelBuilderExtensions.cs
  - Trax.Effect/src/Trax.Effect.Data.Postgres/Utils/PostgresTransport.cs
redirect_from:
  - /docs/sdk-reference/configuration/add-postgres-effect
---

# UsePostgres

The PostgreSQL data provider. Persists train metadata, logs, manifests, the work queue, dead letters and the rest
of the `trax` tables in a Postgres database, and migrates its schema on startup.

## Signatures

```csharp fragment
public static TraxEffectBuilderWithData UsePostgres(
    this TraxEffectBuilder configurationBuilder,
    string connectionString
)

public static TraxEffectBuilderWithData UsePostgres(
    this TraxEffectBuilder configurationBuilder,
    string connectionString,
    Action<NpgsqlDataSourceBuilder>? configureDataSource
)

public static TraxEffectBuilder AllowInsecurePostgresTransport(
    this TraxEffectBuilder builder
)
```

## Parameters

| Parameter | Type | Description |
|-----------|------|-------------|
| `connectionString` | `string` | The Npgsql connection string, such as `"Host=localhost;Database=trax;Username=postgres;Password=password"` |
| `configureDataSource` | `Action<NpgsqlDataSourceBuilder>?` | Called on the data source builder after Trax maps its enums and before `Build()`: pool size, timeouts, multiplexing. `null` leaves the defaults. |

## Returns

`TraxEffectBuilderWithData`, which carries the methods that need a data provider. See
[AddEffects](/docs/sdk-reference/configuration/add-effects#traxeffectbuilderwithdata).

## Behavior

Unless [SkipMigrations](/docs/sdk-reference/configuration/skip-migrations) was called earlier in the chain,
`UsePostgres` runs `DatabaseMigrator.Migrate(connectionString)` synchronously before it registers anything, so the
database must be reachable when the host is configured. See
[DatabaseMigrator](/docs/sdk-reference/configuration/database-migrator). A process started with
`--trax-export-client <path>` skips the migration, so configuring the host opens no database, and registers a hosted
service that refuses to start the host if it serves anyway (see
[Client manifest](/docs/sdk-reference/statemachine-api/client-manifest#behavior)). It sets `HasDataProvider` and
`HasDatabaseProvider`.

- The migration's scripts wait at most five seconds for a table lock. When one gives up, the migrator runs the
  pending scripts again, up to ten times, then fails startup with Postgres error `55P03`. See
  [Writing Migrations](/docs/contributing/writing-migrations#every-postgres-script-can-run-again).
- Postgres refuses the NUL character in `text` and `jsonb`. Every string Trax writes through this provider has each
  NUL replaced with U+FFFD. A column that identifies a row (a key, a foreign key, an indexed column, a work queue
  entry's external id or subject key) is compared exactly, so its NUL is kept and Postgres refuses the write;
  `WorkQueue.Create` refuses a subject key holding a NUL before that. SQLite and the in-memory provider store NUL
  unchanged.
- When Postgres refuses a run's row because of a value it carries (SQLSTATE `22001`, `22021`, `22P05` or `54000`,
  or text the client cannot encode, such as half of a surrogate pair), the data context raises
  `StoreRefusedContentException`, and Trax writes the row again with the output replaced by
  `{"_unrecorded": true}` and the failure message and stack trace replaced by fixed text, keeping the state, end
  time, failure type, junction and class. An input refused on the run's first write is replaced the same way. The
  original error is logged, and it propagates only when the second write fails too. Lifecycle hooks still receive
  the real output and failure message. Any other failure propagates without a second write.

### Transport security

`UsePostgres` throws `InvalidOperationException` before it migrates or opens anything when the connection string
reaches a server that is not on this machine without verifying its certificate. Without that, the password and every
run's input, output and failure can be read or changed on the way: `Disable` sends them in cleartext, `Allow` and
`Prefer` (Npgsql's default, used when the connection string names no mode) fall back to cleartext when the server
offers no TLS, and `Require` encrypts without checking who answered. `VerifyCA` checks the certificate's chain but not
the name it was issued for, so it counts only with a root certificate that names the server's own CA (`Root
Certificate`, or `PGSSLROOTCERT`); against the system's trusted CAs it would accept a certificate issued for any name.
Up to 1.72.0 any mode was accepted; up to 1.73.0 `VerifyCA` was accepted without a root certificate.

| Connection string | Result |
|---|---|
| `Host=localhost`, `127.0.0.0/8`, `::1`, a Unix socket (`Host=/var/run/postgresql`), any mode | Accepted |
| Another host with `SSL Mode=VerifyFull` | Accepted |
| Another host with `SSL Mode=VerifyCA` and `Root Certificate` (or `PGSSLROOTCERT`) | Accepted |
| Another host with `SSL Mode=VerifyCA` and no root certificate | Refused, unless the host opts out |
| Another host with no mode, or `Disable`, `Allow`, `Prefer` or `Require` | Refused, unless the host opts out |
| Several hosts (`Host=a,b`) | Each is checked; one unverified remote host refuses the string |
| No host (`PGHOST` names it) | `PGHOST` is checked |

`VerifyFull` checks the server's certificate against the system's trusted CAs, or the file `Root Certificate`
names, and that it was issued for the host. For RDS, see [The RDS CA bundle](#the-rds-ca-bundle).

The host opts out by name, in either of two ways:

- `effects.AllowInsecurePostgresTransport()`, called before `UsePostgres`, like
  [SkipMigrations](/docs/sdk-reference/configuration/skip-migrations).
- The environment variable `TRAX_POSTGRES_INSECURE_TRANSPORT` set to `allow` (`PostgresTransport.Variable` and
  `PostgresTransport.AllowValue`). Any other value leaves the connection refused. `trax deploy` sets it on compose,
  podman and Kubernetes for the database it runs beside the app, which the app reaches by name on its own network.

Opt out only when the network to the server is trusted. While an opt-out lets a connection through, the data
source logs a warning naming the hosts when it is built. A process started only to export its client manifest or
its deployment needs opens no database and is not checked. Only the connection string is read: a mode set in
`configureDataSource` is not seen, because the migration runs on the connection string, and `PGSSLMODE` is not read.
`DatabaseMigrator.Migrate` and `BuildDataSource`, called directly, check nothing.

`PostgresTransport.UnverifiedRemoteHosts(connectionString)` returns the hosts the rule would refuse, for a check of
your own.

### The data source

The `NpgsqlDataSource` is built by the container, once per service provider, with
`ModelBuilderExtensions.BuildDataSource(connectionString, configureDataSource)`, and disposed with that provider,
which closes its connection pool. Two providers built from one service collection each get their own. It maps
these enums to their `trax` schema types: `TrainState`, `FailureClass`, `LogLevel`, `ScheduleType`,
`DeadLetterStatus`, `WorkQueueStatus`, `MisfirePolicy`, `JunctionRunKind`, `JunctionRunState`,
`SnapshotOwnerKind`, `SnapshotTransitionKind` and `SnapshotTransitionActor`.

`BuildDataSource(connectionString)` and `BuildDataSource(connectionString, configure)` are public, for code that
needs a data source mapped the same way outside the container.

### Registered services

| Service | Lifetime | Role |
|---------|----------|------|
| `NpgsqlDataSource` | Singleton | The data source above |
| `IDbContextFactory<PostgresContext>` | Singleton | Creates `PostgresContext`, Trax's EF Core context over the data source |
| [IDataContext](/docs/sdk-reference/configuration/i-data-context) | Scoped | A `PostgresContext` from the factory |
| `IDataContextProviderFactory` | Singleton | The Postgres data context provider factory, registered as a non-toggleable effect, so it persists every run |
| [ISqlDialect](/docs/sdk-reference/configuration/i-sql-dialect) | Singleton | The Postgres dialect |
| [IQueuedWorkListener](/docs/sdk-reference/configuration/i-queued-work-listener) | Singleton | Hears `trax_queued_work` notifications from every host |
| `IInvokedRunListener`, `ISnapshotNoticeSource` | Singleton | The notifications the state machine runtime waits on |
| `ICheckpointRows` | Singleton, if none is registered | The rows checkpoints are stored in |
| `IHostedService` (`HostHeartbeatService`) | Singleton | Writes this host's row in `trax.host_heartbeat` at start and every 15 seconds. See [Host Tracking](/docs/sdk-reference/configuration/host-tracking#heartbeat). |
| `TimeProvider` | Singleton, if none is registered | `TimeProvider.System`, the clock every Trax service reads, as [AddTrax](/docs/sdk-reference/configuration/add-trax#registered-services) registers it |
| `ITraxFeatureDbConfigurator` | Singleton | A `DelegateFeatureDbConfigurator` that points a feature's own `DbContext` at the same data source (`UseNpgsql`), so it needs no `AddDbContext` of the host's |

### The RDS CA bundle

The package puts Amazon's RDS CA bundle (the CAs that sign every RDS server certificate) in the app's build and
publish output at `trax/rds-global-bundle.pem`, so an image built with `dotnet publish -t:PublishContainer` has it at
`/app/trax/rds-global-bundle.pem`. A connection to RDS verifies the server against it with
`SSL Mode=VerifyFull;Root Certificate=/app/trax/rds-global-bundle.pem`, as the stack `trax deploy` generates does.
The bundle is part of the package, fetched once from `truststore.pki.rds.amazonaws.com`; nothing downloads it when
the app builds or starts.

## Examples

```csharp compile
services.AddTrax(trax => trax
    .AddEffects(effects => effects
        .UsePostgres("Host=localhost;Database=trax;Username=postgres;Password=password")
        .AddDataContextLogging()
    )
    .AddMediator(typeof(IShipOrderTrain).Assembly)
);
```

With the connection pool tuned:

```csharp compile
services.AddTrax(trax => trax
    .AddEffects(effects => effects
        .UsePostgres(connectionString, dataSource =>
        {
            dataSource.ConnectionStringBuilder.MaxPoolSize = 50;
            dataSource.ConnectionStringBuilder.MinPoolSize = 5;
            dataSource.ConnectionStringBuilder.ConnectionIdleLifetime = 300;
        })
    )
    .AddMediator(typeof(IShipOrderTrain).Assembly)
);
```

## See also

- [UseSqlite](/docs/sdk-reference/configuration/use-sqlite), [UseInMemory](/docs/sdk-reference/configuration/use-in-memory), [SkipMigrations](/docs/sdk-reference/configuration/skip-migrations)
- [Data Persistence](/docs/effect/effect-providers/data-persistence)
- [SQLite and Postgres](/docs/effect/sqlite-and-postgres)
