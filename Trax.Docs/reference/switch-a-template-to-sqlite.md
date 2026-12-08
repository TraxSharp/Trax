---
title: Switch a template to SQLite
description: "Point a project made from a Trax template at a SQLite file with UseSqlite, and give the application's own context a file of its own."
type: how-to
area: tooling
nav_order: 5
source:
  - Trax.Samples/templates/content
---

# Switch a template to SQLite

The [project templates](/docs/reference/templates) record runs in memory in Development, and in Postgres when
`ConnectionStrings:Trax` is set ([Switch a template to Postgres](/docs/reference/switch-a-template-to-postgres)). A
SQLite file sits between the two: runs survive a restart and queued work runs, with no database server, for one
process on one machine. Several processes sharing one file do not coordinate dispatch, so a host that will run as
several copies uses Postgres.

These steps use `trax-hub`; `trax-api` and `trax-scheduler` change the same lines.

## Record runs in a file

1. Add the provider package, at the version of the project's other `Trax.*` packages (in `Directory.Packages.props`):

   ```bash
   dotnet add package Trax.Effect.Data.Sqlite --version <the Trax version>
   ```

2. Put a connection string in `appsettings.Development.json`:

   ```json
   {
     "ConnectionStrings": {
       "Trax": "Data Source=trax.db"
     }
   }
   ```

3. In `Program.cs`, add `using Trax.Effect.Data.Sqlite.Extensions;` and record runs with `UseSqlite` where the
   template calls `UsePostgres`:

   ```csharp fragment
   effects => (traxDatabase is null ? effects.UseInMemory() : effects.UseSqlite(traxDatabase))
   ```

4. Run the host. `UseSqlite` creates the file (on Linux and macOS, readable by your user only), migrates Trax's
   tables into it at startup, and switches it to WAL mode
   ([UseSqlite](/docs/sdk-reference/configuration/use-sqlite)). Runs now survive a restart. In `trax-hub` and
   `trax-scheduler`, a `[TraxMutation]` called with `mode: QUEUE` runs on the scheduler's local workers; `trax-api`
   has no scheduler.

SQLite takes one write at a time, so the scheduler starts one local worker on it: a long job holds up every other
until it ends. Set `ConfigureLocalWorkers(o => o.WorkerCount = ...)` on `AddScheduler` to run more at once
([ConfigureLocalWorkers](/docs/sdk-reference/scheduler-api/configure-local-workers)).

## Give the application context its own file

`AppDbContext`, in the `trax-hub` and `trax-api` templates, stays in memory until you move it. Move it to a file of
its own, not to `trax.db`. `Program.cs` creates its tables with `EnsureCreated()`, which creates nothing in a
database that already has tables, and by the time it runs `UseSqlite` has put Trax's tables in `trax.db`. The host
starts without an error, and the first query of `AppDbContext` fails with `no such table: notes`.

EF Core's SQLite provider came with `Trax.Effect.Data.Sqlite`, so there is no package to add.

1. Add the file's connection string beside Trax's:

   ```json
   {
     "ConnectionStrings": {
       "Trax": "Data Source=trax.db",
       "App": "Data Source=app.db"
     }
   }
   ```

2. In `Program.cs`, change `UseInMemoryDatabase("app")` to `UseSqlite`:

   ```csharp fragment
   builder.Services.AddDbContextFactory<AppDbContext>(options =>
       options.UseSqlite(
           builder.Configuration.GetConnectionString("App")
               ?? throw new InvalidOperationException("ConnectionStrings:App is not set.")
       )
   );
   ```

`EnsureCreated()` now finds an empty file and creates the `notes` table. It never changes a table it created, so
once the model changes, move to EF Core migrations, as
[Move a domain data context to EF migrations](/docs/effect/move-a-domain-data-context-to-ef-migrations) does for
Postgres.

## SDK Reference

> [UseSqlite](/docs/sdk-reference/configuration/use-sqlite) | [UseInMemory](/docs/sdk-reference/configuration/use-in-memory) | [ConfigureLocalWorkers](/docs/sdk-reference/scheduler-api/configure-local-workers)
