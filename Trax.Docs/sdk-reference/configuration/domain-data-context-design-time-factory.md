---
title: DomainDataContextDesignTimeFactory
description: Reference for DomainDataContextDesignTimeFactory, what dotnet ef builds a PostgreSQL domain data context from instead of starting the host.
type: reference
area: data
parent: Configuration
grand_parent: SDK Reference
nav_order: 41
package: Trax.Effect.Data.Postgres
namespace:
  - Trax.Effect.Data.Postgres.Services.DomainContext
source:
  - Trax.Effect/src/Trax.Effect.Data.Postgres/Services/DomainContext/DomainDataContextDesignTimeFactory.cs
---

# DomainDataContextDesignTimeFactory

What `dotnet ef` builds a PostgreSQL [domain data context](/docs/sdk-reference/configuration/domain-data-context) from,
instead of starting the host. Derive a class from it, with no body, in the project that holds the context.

## Signatures

```csharp fragment
namespace Trax.Effect.Data.Postgres.Services.DomainContext;

public abstract class DomainDataContextDesignTimeFactory<TContext> : IDesignTimeDbContextFactory<TContext>
    where TContext : DbContext
{
    public const string PlaceholderConnectionString = "Host=localhost";

    protected DomainDataContextDesignTimeFactory();

    public TContext CreateDbContext(string[] args);
}
```

## Behavior

- `CreateDbContext` builds `TContext` through its public constructor that takes only `DbContextOptions<TContext>`,
  with Npgsql options on `PlaceholderConnectionString`. It opens no connection, so `dotnet ef migrations add` reads the
  model offline. `dotnet ef database update --connection "..."` names the database to update.
- The migrations history table goes where it goes in the host: in the context's own schema when it sets
  `MigrationsHistoryInSchema`, otherwise where EF puts it.
- Throws `InvalidOperationException` when `TContext` has no public constructor that takes only its options. A context
  that takes the caller keeps one that passes a caller who sees nothing.
- `args` is not read.

A project with no design-time factory has the tools build its host instead. `UsePostgres` and `UseSqlite` then skip
Trax's own schema migration (`EF.IsDesignTime`), and nothing else.

## Example

```csharp fragment
using Trax.Effect.Data.Postgres.Services.DomainContext;

public sealed class ShopDbContextFactory : DomainDataContextDesignTimeFactory<ShopDbContext>;
```

## See also

- [Move a domain data context to EF migrations](/docs/effect/move-a-domain-data-context-to-ef-migrations)
