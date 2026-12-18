---
title: DomainDataContext
description: Reference for DomainDataContext, AddDomainDataContext, EnsureSchemaCreatedAsync and IEntityReference, the helpers for your own one-schema EF Core contexts.
type: reference
area: data
parent: Configuration
grand_parent: SDK Reference
nav_order: 41
package: Trax.Effect.Data
namespace:
  - Trax.Effect.Data.Services.DomainContext
  - Trax.Effect.Data.Models
source:
  - Trax.Effect/src/Trax.Effect.Data/Services/DomainContext/DomainDataContext.cs
  - Trax.Effect/src/Trax.Effect.Data/Services/DomainContext/IDomainDataContext.cs
  - Trax.Effect/src/Trax.Effect.Data/Services/DomainContext/DomainDataContextServiceCollectionExtensions.cs
  - Trax.Effect/src/Trax.Effect.Data/Models/IEntityReference.cs
---

# DomainDataContext

The base class and registration helpers for your own EF Core data contexts: one project, one schema, one context. A
domain context holds application data, separate from Trax's [IDataContext](/docs/sdk-reference/configuration/i-data-context),
and can share its database.

## Signatures

```csharp fragment
namespace Trax.Effect.Data.Services.DomainContext;

public abstract class DomainDataContext<TSelf> : DbContext, IDomainDataContext
    where TSelf : DbContext
{
    protected DomainDataContext(DbContextOptions<TSelf> options);

    protected abstract string Schema { get; }
    protected virtual bool MigrationsHistoryInSchema { get; }
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder);
    protected sealed override void OnModelCreating(ModelBuilder modelBuilder);

    public TSelf Raw();
}

public interface IDomainDataContext
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public static class DomainDataContextServiceCollectionExtensions
{
    public static IServiceCollection AddDomainDataContext<TInterface, TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> configureProvider
    )
        where TInterface : class
        where TContext : DbContext, TInterface;

    public static Task EnsureSchemaCreatedAsync<TContext>(
        this IServiceProvider services,
        CancellationToken cancellationToken = default
    )
        where TContext : DbContext;
}
```

```csharp fragment
namespace Trax.Effect.Data.Models;

public interface IEntityReference;
```

## Members

| Member | Description |
|--------|-------------|
| `Schema` | The one schema this context owns. Every table it maps lands there. |
| `ConfigureModel(ModelBuilder)` | Your mapping: keys, indexes, relationships, cross-schema reads. The base sets the default schema, so it does not call `HasDefaultSchema`. |
| `MigrationsHistoryInSchema` | `false` by default, which leaves the EF migrations history where EF puts it, in the database's default schema. Override it to return `true` and, on PostgreSQL, the history table goes in `Schema`. Opt in only for a database with no history yet: one whose history is in `public` would apply every migration again. |
| `OnConfiguring` | When `MigrationsHistoryInSchema` is `true`, on PostgreSQL, puts the EF migrations history table in `Schema` unless the provider options name a history table schema. An override calls the base. |
| `OnModelCreating` | Sealed. Sets `Schema` as the default schema on PostgreSQL (SQLite and the in-memory provider have none), calls `ConfigureModel`, then makes every `DateTime` property read back as UTC. |
| `Raw()` | This context as the concrete `TSelf`, for code holding the companion interface that needs an EF member the interface does not surface |
| `IDomainDataContext.SaveChangesAsync` | The `DbContext` method, surfaced on the companion interface |
| `IEntityReference` | A marker for a scalar-only interface over an entity another schema owns. A context that reads such an entity exposes it through an `I{Entity}Reference : IEntityReference` that declares only scalar columns, because the entity's navigations are ignored in the reading context and would throw at query time. |

## Parameters

| Method | Parameter | Description |
|--------|-----------|-------------|
| `AddDomainDataContext` | `configureProvider` | Configures the EF provider, for example `o => o.UseNpgsql(connectionString)` |
| `EnsureSchemaCreatedAsync` | `cancellationToken` | Cancels the creation |

## Behavior

### AddDomainDataContext

Registers a context factory for `TContext`, and `TInterface` as a scoped service created from it.

- A context whose public constructors take only its options gets a pooled factory.
- A context with any constructor that takes something else (the caller an owner-scope query filter reads, for one) is
  never pooled. A pooled context is built from its options alone and handed from one scope to the next, so its filter
  would read the wrong caller or none. It gets a scoped factory instead, which builds each context with the services of
  the scope resolving it. With two constructors, mark the container's `[ActivatorUtilitiesConstructor]`. See
  [Owner-scoped contexts](/docs/effect/effect-providers/domain-data-contexts#owner-scoped-contexts).
- The migrations history table stays where EF puts it unless the context sets `MigrationsHistoryInSchema`. Then, on
  PostgreSQL, it goes in the context's schema unless the provider options name one (`DomainDataContext.OnConfiguring`
  does it for a factory you register yourself).

### EnsureSchemaCreatedAsync

Creates the context's schema and whichever of its tables do not exist yet. On a relational provider it creates the
schema if it is missing, checks which of the model's tables exist, and runs the create statements for the rest in one
transaction: each missing table with its keys, indexes, foreign keys and seed rows. On the in-memory provider it calls
`EnsureCreatedAsync`.

- A sequence is checked and created like a table. A statement tied to no table or sequence (a Postgres extension or
  enum) runs only when none of the context's own tables, the ones in its default schema, exist yet.
- On Postgres the check and create hold a session advisory lock, so hosts starting together create everything once.
- A second run over a created schema runs nothing, and a table added to the model later is created on the next start.
  Tables are compared by name only: a column added to an existing table's model is not added.
- Throws the provider's `DbException` when the database refuses a create statement; the transaction rolls back, so no
  table of that run is left behind.
- Throws `InvalidOperationException` when the schema name is not a plain identifier (letters, digits and underscores,
  starting with a letter or underscore).

`EnsureSchemaCreatedAsync` is meant for demos and tests; [Moving to EF migrations](/docs/effect/effect-providers/domain-data-contexts#moving-to-ef-migrations)
shows the switch to migrations.

## Example

```csharp compile
using Microsoft.EntityFrameworkCore;
using Trax.Effect.Data.Services.DomainContext;

services.AddDomainDataContext<ICatalogDbContext, CatalogDbContext>(o => o.UseInMemoryDatabase("catalog"));

public class Book
{
    public int Id { get; set; }
    public string Isbn { get; set; } = "";
}

public interface ICatalogDbContext : IDomainDataContext
{
    DbSet<Book> Books { get; }
}

public class CatalogDbContext(DbContextOptions<CatalogDbContext> options)
    : DomainDataContext<CatalogDbContext>(options), ICatalogDbContext
{
    public DbSet<Book> Books => Set<Book>();

    protected override string Schema => "catalog";

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Book>().HasIndex(b => b.Isbn).IsUnique();
}
```

## See also

- [DomainDataContextDesignTimeFactory](/docs/sdk-reference/configuration/domain-data-context-design-time-factory), what `dotnet ef` builds a PostgreSQL domain context from

- [Domain Data Contexts](/docs/effect/effect-providers/domain-data-contexts), the conventions, PostgreSQL enum columns and cross-schema reads
- [Architecture Guards](/docs/reference/architecture-guards), the checks that enforce them
