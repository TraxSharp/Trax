---
title: Move a domain data context to EF migrations
description: "Replace EnsureSchemaCreatedAsync with EF Core migrations for a DomainDataContext, including a database that EnsureSchemaCreatedAsync already created."
type: how-to
area: data
nav_order: 2
source:
  - Trax.Effect/src/Trax.Effect.Data/Services/DomainContext
---

# Move a domain data context to EF migrations

A `DomainDataContext` takes ordinary EF Core migrations. Trax's own tables are migrated separately, by `UsePostgres` during service registration and tracked in `trax.migrations`, so the two never touch each other's history. This page assumes a context set up as in [Add a domain data context](/docs/effect/effect-providers/domain-data-contexts).

## 1. Add the EF tools

The design package goes in the project that holds the context, and the `dotnet-ef` tool at the same EF Core version as the rest of the app:

```bash
dotnet add package Microsoft.EntityFrameworkCore.Design
dotnet new tool-manifest
dotnet tool install dotnet-ef
```

## 2. Add a design-time factory

`dotnet ef` builds the context from it instead of starting your host, which would run the rest of `Program.cs`. Derive one from `DomainDataContextDesignTimeFactory`, with no body:

```csharp compile=shop
using Trax.Effect.Data.Postgres.Services.DomainContext;

public sealed class ShopDbContextFactory : DomainDataContextDesignTimeFactory<ShopDbContext>;
```

It builds the context from Npgsql options alone, through the constructor that takes only options, and connects to nothing: `dotnet ef migrations add` reads the model offline. `dotnet ef database update --connection "..."` names the database to update. The base's sealed `OnModelCreating` is no obstacle: the tools build the model through it, schema and UTC converter included, so the migrations carry `EnsureSchema("shop")` and every table in that schema.

A host the tools do start, when there is no factory, skips Trax's own migration while it is built (`EF.IsDesignTime`), and nothing else.

## 3. Where the history goes

By default EF keeps the migrations history in the database's default schema, `public."__EFMigrationsHistory"`, shared by every context that leaves it there. Trax does not move it: a database migrated before keeps finding its history.

A context whose database has no history yet can keep it beside its tables, in `shop."__EFMigrationsHistory"`, by opting in:

```csharp fragment
using Microsoft.EntityFrameworkCore;
using Trax.Effect.Data.Services.DomainContext;

public class ShopDbContext(DbContextOptions<ShopDbContext> options)
    : DomainDataContext<ShopDbContext>(options), IShopDbContext
{
    protected override string Schema => "shop";

    protected override bool MigrationsHistoryInSchema => true;

    protected override void ConfigureModel(ModelBuilder modelBuilder) { }
}
```

The design-time factory and the host build the context the same way, so the tools and the app agree. Do not opt in a context whose history is already in `public`: its next migration would find no history and apply every migration again. Options that name a history table (`npgsql.MigrationsHistoryTable(...)`) win either way.

## 4. Apply migrations at startup

Apply them at startup, or from a deployment step, in place of `EnsureSchemaCreatedAsync`:

```csharp compile=shop
using Microsoft.EntityFrameworkCore;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Services.DomainContext;
using Trax.Effect.Extensions;

builder.Services.AddDomainDataContext<IShopDbContext, ShopDbContext>(o =>
    o.UseNpgsql(connectionString));
builder.Services.AddTrax(trax => trax.AddEffects(e => e.UsePostgres(connectionString)));

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ShopDbContext>>();
    await using var db = await factory.CreateDbContextAsync();
    await db.Database.MigrateAsync();
}
```

## 5. Generate the first migration

```bash
dotnet ef migrations add Initial -o Data/Migrations
```

On a fresh database the first `MigrateAsync` logs one `Error` from EF Core, a failed `SELECT` from the history table before it creates that table; later starts log none. `MigrateAsync` refuses to start the host (`PendingModelChangesWarning`) when the model has changed without a migration. The `NoPendingModelChanges` [architecture guard](/docs/reference/architecture-guards) catches that in CI: list the context in `MigrationContexts`.

## A database EnsureSchemaCreatedAsync already created

It has the tables and no history, so the first `MigrateAsync` fails with `42P07: relation "Orders" already exists`. Generate `Initial` from the model exactly as deployed, then record it as applied once, before the new code starts:

```sql
CREATE TABLE IF NOT EXISTS public."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
    "ProductVersion" character varying(32) NOT NULL);
INSERT INTO public."__EFMigrationsHistory" VALUES ('20261003182101_Initial', '10.0.12');
```

Use `shop` in place of `public` for a context that keeps its history in its own schema, the migration's full id (its file name) and your EF Core version. Every later migration then applies normally.

## SDK Reference

> [DomainDataContext](/docs/sdk-reference/configuration/domain-data-context) | [UsePostgres](/docs/sdk-reference/configuration/use-postgres) | [Architecture guards](/docs/reference/architecture-guards)
