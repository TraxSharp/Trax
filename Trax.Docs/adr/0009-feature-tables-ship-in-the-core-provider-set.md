---
authors: [Theauxm]
repos: [effect, api, scheduler]
areas: [migrations, providers]
status: accepted
---

# Feature-package tables ship in the core provider migration set

A higher-level feature package does not carry its own migrations. Its table DDL goes into
the core `Trax.Effect.Data.<Provider>` migration set, alongside every other Trax table.
`035_persisted_operations.sql`, `040_state_machine_snapshots.sql` and `047_runner_nonce.sql` are
all in the core Postgres provider, and `Trax.StateMachine.Persistence` has no `Migrations` folder at
all.

## Status

**Accepted.**

## Why this binds three repos

The DDL lives in `Trax.Effect`, but the feature packages that need it do not all. The
persisted-operations feature is `Trax.Api.GraphQL.PersistedOperations`, and the runner nonce
store is in `Trax.Scheduler`, so a Trax.Api or Trax.Scheduler developer adding a table is
exactly the person who can break this, and a Trax.Effect-local record would never reach them.

## Why this is written down

Because it looks backwards. A feature package owning its own schema is the obvious layout,
and someone tidying this up would move the files without anything stopping them.

The reason is mechanical: DbUp is pointed at exactly one assembly
(`typeof(AssemblyMarker).Assembly`, the provider), so a `.sql` file embedded anywhere else
is never discovered. It does not fail. It silently never runs, and the feature looks broken
at query time in a way that points at the wrong place.

## Consequences

**This does not invert the dependency.** The `.sql` is text, and the provider references
nothing from the feature package.

**The DDL is not all that ships.** The table's model, mapping and `DbSet` on `IDataContext` ship
in Trax.Effect with it, and the feature reaches the table through them rather than through SQL of
its own: [0036](./0036-a-feature-table-ships-with-its-model-in-effect.md).

**A host that does not enable these features carries empty tables.** Five of them:
`snapshot_draft` and `effect_claim` from `040`, `persisted_operation` and
`persisted_operation_history` from `035`, and `runner_nonce` from `047` (scheduler/0009). That is the accepted price, and it is small against
a table that is silently missing when the feature is on.

## Exemplars

- [Persisted Operations](/docs/persisted-operations), [State Machines](/docs/statemachine)
  and the runner nonce store in [Remote Execution](/docs/scheduler/remote-execution) are the
  features whose tables ship this way.

**Enforced elsewhere:** `FeatureTablesShipInTheProviderSetTests` in Trax.Effect's `Tests.Meta`
fails when a shipped project (any `src/` csproj) other than `Trax.Effect.Data.Postgres` and
`Trax.Effect.Data.Sqlite` embeds a `.sql` file.

Not covered: the scan reads `EmbeddedResource` items as written, so one built from another item
(`@(...)`) and SQL kept as a C# string are not seen.

## Changelog

- **2026-12-28**: Enforced: `FeatureTablesShipInTheProviderSetTests` refuses embedded `.sql`
  outside the two provider assemblies.

- **2026-09-28**: Points to [0036](./0036-a-feature-table-ships-with-its-model-in-effect.md), which
  ships the table's model with its DDL.
- **2026-09-27**: Binds the Scheduler too: its runner nonce store's `runner_nonce` table ships
  as Postgres `047` and Sqlite `012`.
- **2026-09-11**: Recorded. Moved from the Trax.Effect corpus: the persisted-operations
  feature package lives in Trax.Api, so the decision binds both repos.
