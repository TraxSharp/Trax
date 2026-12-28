---
title: Leaving Trax
description: "What a team keeps and what it rewrites if it stops using Trax: the licence, the trax schema, trains, machines, the GraphQL clients and the scheduler."
type: explanation
area: general
nav_order: 4
source:
  - Trax.Effect/src/Trax.Effect.Data.Postgres/Migrations
---

# Leaving Trax

This page is for a team deciding whether it can get out again. It says what stays yours, what stops working when the
Trax packages are removed, and what you would write in their place.

## The licence

Every package, the npm package `@traxsharp/state-machine` and the repository are MIT licensed, and there is no
commercial edition. You can keep using the last version you have, fork it, or copy the parts you need into your own
code.

## Where the data lives

Trax keeps its data in your database, not in a service. With `UsePostgres` it creates a `trax` schema in the database
your connection string names and migrates it at startup, journaled by DbUp in `trax.migrations`. Its tables, listed in
full on [Trax data model](/docs/effect/data-model):

- runs and what they did: `metadata`, `log`, `junction_run`, `decision`, `checkpoint`
- the scheduler: `manifest`, `manifest_group`, `work_queue`, `dead_letter`, `background_job`, `scheduler_config`
- machines: `snapshot_draft` (one row per instance: `machine`, `version`, `state`, and `context` as `jsonb`),
  `snapshot_transition`, `machine_policy_fire`, `machine_read`, `effect_claim`
- the API: `persisted_operation`, `persisted_operation_history`
- hosts: `host_heartbeat`, `drain`, `runner_nonce`

Everything Trax creates in Postgres is in that schema (tables, enum types, trigger functions), except the `pg_trgm`
extension, which the log search migrations install in the first schema on the search path, normally `public`. With
`UseSqlite` the same tables have no schema prefix and sit in the file the connection string names.

Your own tables are yours. A `DomainDataContext` is a plain EF Core `DbContext` that sets its default schema and stores
`DateTime` values as UTC; change its base class to `DbContext`, set the schema in `OnModelCreating`, and the tables
stay where they are. A context that overrides `MigrationsHistoryInSchema` to `true`, as the book's shop does, keeps its
EF history table in its own schema, and that comes from the base class too. Once it derives `DbContext`, name the table
in its provider options, or the next `MigrateAsync` looks in `public."__EFMigrationsHistory"`, finds nothing, applies
every migration again and fails with `42P07`:

```csharp fragment
options.UseNpgsql(
    connectionString,
    npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "shop")
);
```

Use the context's schema in place of `shop`, in the host and in the design-time factory both. A context whose tables
`EnsureSchemaCreatedAsync` made has no migration history yet: [Move a domain data context to EF
migrations](/docs/effect/move-a-domain-data-context-to-ef-migrations) gives it one, and says where the history goes.
You want that before Trax goes.

To keep the run history, dump the schema before you drop it. Stop every host first: a host that still calls
`UsePostgres` creates the schema again at startup.

```bash
pg_dump --schema=trax --format=custom --file=trax.dump "$DATABASE_URL"
```

```sql
DROP SCHEMA trax CASCADE;
-- Only if nothing else in the database uses it:
DROP EXTENSION IF EXISTS pg_trgm;
```

`CASCADE` also drops any foreign key or view of yours that points into `trax`, so look for those first.

## Trains and junctions

A train is a C# class deriving `ServiceTrain<TIn, TOut>` (or `Train<TIn, TOut>` from Trax.Core alone) whose
`Junctions()` declares a chain of steps. A step is either a junction class, whose `Run` method holds the logic and
whose dependencies come in through the constructor, or an inline step, a lambda written in the chain itself. The
junction's `Run` is your business logic and it moves over unchanged; an inline step moves out as a plain function (or
a private method of the service that replaces the train), taking as parameters what Trax passed it.

What you rewrite is the wiring: a service that calls each step in order and passes the values along, plus the
`Either<Exception, T>` and `Unit` types from `Trax.Core.Functional` wherever your code names them. What you lose is
what Trax did around the chain: a recorded row per run with its input, output and failure, the check at startup that
every junction's input is produced by an earlier step, checkpoints and resume, decision recording and replay, and
dispatch by input type through the mediator. Trax.Effect also ships a source generator that writes the `I{Train}`
interface for a `partial` train; once the package is gone, an interface your code uses has to be written by hand.

## Machines

A machine is a file you own in either form: a C# class built with Trax's builder, or Gherkin features and a lexicon
from which `trax machine from-gherkin` writes `<machine>.ir.json`, `host.json` and `glossary.json`. All of these are
plain text in your repository, and the [IR format](/docs/sdk-reference/statemachine-api/ir-format) is documented. The
engines that run the IR, in C# and TypeScript, are Trax's. A machine kept after Trax means keeping those packages, or
rewriting its states, moves and guards in another state machine library, with the IR as the specification.

An instance's state is its row in `trax.snapshot_draft`, the same four fields a snapshot has, so it can be read and
migrated with SQL. The features also run as tests through Trax; without it, the `.feature` files are documentation
until you bind their steps in another runner.

## The GraphQL surface and generated clients

The schema is built at startup from your attributes (`[TraxMutation]`, `[TraxQuery]`, `[TraxQueryModel]`) and the
machines you serve, by `Trax.Api.GraphQL` on HotChocolate. Remove the package and the endpoint is gone, along with the
operations console, which is a React app served over it. The replacement is your own HotChocolate types or controllers
calling the same services.

`trax client` writes clients into your repository, and you can keep them. The TypeScript client (`*.g.ts`,
`trax.documents.json`, `schema.graphql`) imports `@traxsharp/state-machine` and `graphql-ws`. The C# client that
`trax client --target dotnet` writes (`*.g.cs` and its own `trax.documents.json`) is built on the `Trax.Client`
package, which has no other Trax dependency, so it can stay after the server packages go. Both send each request as a
document id and variables, which only a Trax host that registered `trax.documents.json` understands. Pointed at another
server, a client needs that server to resolve the same ids, or the calls rewritten to send the documents in your
`.graphql` files.

## Scheduled jobs

A schedule is a row in `trax.manifest`: the train's name, its input in `properties`, `cron_expression` or
`interval_seconds`, and its retry limit. It got there from your startup code (`ScheduleAsync`) or from the console.
Without Trax.Scheduler nothing reads those rows. A hosted service with a timer covers simple recurring work, and
[Quartz.NET and Hangfire](/docs/reference/comparison/quartz-and-hangfire) cover the rest; neither reads a manifest, so
each schedule is written again in its terms. Retries, dead letters and the per-attempt history go with it.

## Analyzers and implicit usings

`Trax.Analyzers` is opt in. If you turned it on, remove its `PackageReference` (or the `--strict` line a template
added) and its rules stop. The global usings that Trax packages add follow the packages: remove a package and its
usings go with it. To see which files lean on them while the packages are still installed, turn them off in a project
and build:

```xml
<PropertyGroup>
  <TraxImplicitUsings>false</TraxImplicitUsings>
</PropertyGroup>
```

## Leaving part of it

Each package depends on the layers below it, as [Which packages you need](/docs/reference/packages#which-packages-you-need)
lays out, so you remove them from the outside in. The operations console (`Trax.Api.Dashboard`) can go on its own. The
GraphQL packages can go next, then `Trax.Api`. `Trax.Scheduler` can go once nothing references `Trax.Api`, which
depends on it. The mediator comes after the scheduler, which depends on it, and before the machines: `Trax.Mediator`
references `Trax.StateMachine.Persistence`, so machine persistence and `Trax.StateMachine` can go only once the
mediator has. Dropping `Trax.Effect` and its data provider leaves `Trax.Core`: trains that run in process with no
database, which you can keep for as long as they are useful.

## SDK Reference

> [UsePostgres](/docs/sdk-reference/configuration/use-postgres) | [SkipMigrations](/docs/sdk-reference/configuration/skip-migrations) | [DomainDataContext](/docs/sdk-reference/configuration/domain-data-context) | [IR format](/docs/sdk-reference/statemachine-api/ir-format)
