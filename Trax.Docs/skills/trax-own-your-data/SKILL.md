---
name: trax-own-your-data
description: Use when a Trax app stores data of its own, beside the trax tables. Covers adding a DbContext or a DomainDataContext (AddDomainDataContext, the I{Name}DbContext interface, one schema per context), EnsureSchemaCreatedAsync and when it stops being enough, moving to EF Core migrations (dotnet ef, the design-time factory, MigrationsHistoryTable, a database EnsureSchemaCreatedAsync already created, 42P07 and 42P01), migrating the app's contexts with the host (MigrateOnDeploy, SkipMigrations, TRAX_MIGRATIONS), choosing Postgres, SQLite or InMemory, enum columns, owner-scoped contexts with query filters, using a context inside a junction, and exposing an entity as a query model. Also use when someone wants to run dotnet ef against Trax's own tables.
metadata:
  internal: true
---

# Own your data in a Trax app

A Trax app has two kinds of tables in one database, kept by two mechanisms that never touch each other:

| | Trax's tables | Your tables |
|---|---|---|
| Schema | `trax` | One per context: `shop`, `catalog`, ... |
| Context | Trax's own `DataContext`, behind `IDataContext` | Your `DomainDataContext<TSelf>` (or the template's `AppDbContext`) |
| Created and changed by | Numbered SQL scripts shipped in the provider package, applied by `UsePostgres`/`UseSqlite` while services are registered, journaled in `trax.migrations` | `EnsureSchemaCreatedAsync` at first, then ordinary EF Core migrations |
| You edit them | Never | Always |

[Add a domain data context](https://traxsharp.net/docs/effect/effect-providers/domain-data-contexts) is the page to
follow; this skill adds the order of decisions and the traps.

## Decide first

1. **Which provider.** It decides what works, for Trax's tables and for yours.

   | Provider | Fits | Watch for |
   |---|---|---|
   | `UsePostgres` | Anything with more than one process, and production | Nothing below |
   | `UseSqlite` | One process on one machine | No coordination across processes. Enums are stored as integers and JSON as text, so raw SQL does not port to Postgres. No schemas: `DomainDataContext` applies its schema only on Npgsql. |
   | `UseInMemory` | Tests and prototypes | Transactions are accepted and ignored. No batch operations (`ExecuteUpdateAsync`, `ExecuteDeleteAsync`). The scheduler runs a reduced set and GraphQL `mode: QUEUE` is refused. No schemas. |

   [SQLite and Postgres](https://traxsharp.net/docs/effect/sqlite-and-postgres) and
   [UseInMemory](https://traxsharp.net/docs/sdk-reference/configuration/use-in-memory) have the detail. The
   templates read `ConnectionStrings:Trax`; [Switch a template to Postgres](https://traxsharp.net/docs/reference/switch-a-template-to-postgres)
   moves both Trax's tables and the template's `AppDbContext`.

2. **Bootstrap or migrations.** `EnsureSchemaCreatedAsync` creates the schema and any table missing **by name**, and
   never alters a table that exists: a column added later never appears, and nothing says so. It suits a first
   deployment and tests. Once a table has shipped and its shape will change, move the context to EF migrations
   ([what it does on each start](https://traxsharp.net/docs/effect/domain-schema-bootstrap)).

3. **Owned by a user or not.** A context whose every query must be narrowed to the caller is registered differently
   from the start: see [Owner-scoped contexts](#owner-scoped-contexts) before writing the registration.

## Steps

1. **Declare the context and its interface.** One project, one schema, one context. The interface goes in its own
   file, `I{Name}DbContext.cs`, next to the context; the `CompanionInterfaces` guard fails otherwise. The base seals
   `OnModelCreating`: put mapping in `ConfigureModel` and never call `HasDefaultSchema` yourself.

   ```csharp compile=shop
   using Microsoft.EntityFrameworkCore;
   using Trax.Effect.Data.Services.DomainContext;

   public interface IShopDbContext : IDomainDataContext
   {
       DbSet<Order> Orders { get; }
   }
   ```

   ```csharp compile=shop
   using Microsoft.EntityFrameworkCore;
   using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
   using Trax.Effect.Data.Services.DomainContext;

   public class Order
   {
       public long Id { get; set; }
       public string Customer { get; set; } = "";
   }

   public class ShopDbContext(DbContextOptions<ShopDbContext> options)
       : DomainDataContext<ShopDbContext>(options), IShopDbContext
   {
       public DbSet<Order> Orders => Set<Order>();

       protected override string Schema => "shop";

       protected override void ConfigureModel(ModelBuilder modelBuilder) =>
           modelBuilder.Entity<Order>().HasKey(o => o.Id);
   }

   // The app and dotnet ef share these, so the history table stays in the context's own schema.
   public static class ShopDatabase
   {
       public static void Npgsql(NpgsqlDbContextOptionsBuilder npgsql) =>
           npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "shop");
   }
   ```

2. **Register it.** `AddDomainDataContext` registers an `IDbContextFactory<TContext>` and a scoped
   `TInterface`. Application code injects the interface. The factory is pooled only when the context's constructors
   take nothing but options; a context that takes the caller gets a scoped factory, so its filters read each
   request's caller. The EF migrations history stays where EF puts it unless the context overrides
   `MigrationsHistoryInSchema` (only for a database with no history yet).
   A PostgreSQL enum column is mapped in the `UseNpgsql` callback (`npgsql.MapEnum<T>("name", "schema")`), or a
   write fails with `column "x" is of type ... but expression is of type integer`.

3. **Create its tables.** While bootstrapping: `await app.Services.EnsureSchemaCreatedAsync<ShopDbContext>()` after
   `Build()`. Never the plain `Database.EnsureCreated()`: Trax's tables are already in the database by then, so it
   decides the database exists, creates nothing, and the first query fails with `42P01: relation ... does not exist`.

4. **Move to EF migrations when a shipped table changes**
   ([Move a domain data context to EF migrations](https://traxsharp.net/docs/effect/move-a-domain-data-context-to-ef-migrations)):
   add `Microsoft.EntityFrameworkCore.Design` and the `dotnet-ef` tool, then a design-time factory, so `dotnet ef`
   builds the model offline instead of starting the host:

   ```csharp compile=shop
   using Microsoft.EntityFrameworkCore;
   using Microsoft.EntityFrameworkCore.Design;

   public class ShopDbContextFactory : IDesignTimeDbContextFactory<ShopDbContext>
   {
       public ShopDbContext CreateDbContext(string[] args) =>
           new(new DbContextOptionsBuilder<ShopDbContext>()
               .UseNpgsql("Host=localhost;Database=shop", ShopDatabase.Npgsql)
               .Options);
   }
   ```

   ```bash
   dotnet ef migrations add Initial --context ShopDbContext -o Data/Migrations
   ```

   If `EnsureSchemaCreatedAsync` already created the tables in some database, the first migration fails there with
   `42P07: relation ... already exists`. Generate `Initial` from the model exactly as deployed, and insert its row
   into `shop."__EFMigrationsHistory"` once, before the new code starts
   ([the steps](https://traxsharp.net/docs/effect/move-a-domain-data-context-to-ef-migrations#a-database-ensureschemacreatedasync-already-created)).

5. **Apply the migrations with Trax's.** Name the context with `MigrateOnDeploy` and run the host through
   `RunTraxAsync`. A process started with `--trax-migrate` then migrates Trax's tables and each named context
   (applying its EF migrations, or creating missing tables when it has none) and exits without serving:

   ```csharp compile=shop
   using Microsoft.EntityFrameworkCore;
   using Trax.Effect.Data.Extensions;
   using Trax.Effect.Data.Postgres.Extensions;
   using Trax.Effect.Data.Services.DomainContext;
   using Trax.Effect.Extensions;

   builder.Services.AddDomainDataContext<IShopDbContext, ShopDbContext>(o =>
       o.UseNpgsql(connectionString, ShopDatabase.Npgsql));

   builder.Services.AddTrax(trax => trax
       .AddEffects(effects => effects
           .UsePostgres(connectionString)
           .MigrateOnDeploy<ShopDbContext>()));

   var host = builder.Build();
   await host.RunTraxAsync(args);
   ```

   A single process may instead call `Database.MigrateAsync()` on a context from the factory after `Build()`.
   With replicas, migrate once from the deployment and start every serving process with `TRAX_MIGRATIONS=skip`;
   `trax-deploy` covers that flow, and
   [Run migrations outside startup](https://traxsharp.net/docs/effect/run-migrations-outside-startup) has the
   options.

6. **Guard it in CI.** List migrated contexts in `MigrationContexts` on the data-layer guard fixture, so a model
   change without a migration fails a test instead of the next deploy (`MigrateAsync` refuses to start on
   `PendingModelChangesWarning`). `trax-test-your-app` covers adopting the
   [architecture guards](https://traxsharp.net/docs/reference/architecture-guards).

## Using a context inside a junction

```csharp compile=shop
using Trax.Effect.Services.EffectJunction;

public record PlaceOrder(string Customer);

public class SaveOrderJunction(IShopDbContext db) : EffectJunction<PlaceOrder, Order>
{
    public override async Task<Order> Run(PlaceOrder input)
    {
        var order = new Order { Customer = input.Customer };
        db.Orders.Add(order);
        await db.SaveChangesAsync(CancellationToken);
        return order;
    }
}
```

- **Save it yourself.** A domain context is a plain EF context, not an effect provider: the run records its own row
  through Trax's context and never saves yours. Nothing wraps the junctions in one transaction, so a write a junction
  saved stays saved when a later junction fails.
- **One scope per run.** Each run (and each nested train) gets its own DI scope, so two runs never share a context
  ([Each run gets its own scope](https://traxsharp.net/docs/mediator#each-run-gets-its-own-scope)). Do not hold a
  context in a singleton; take the interface in the constructor of a scoped or transient junction.
- **Trax's run record is not yours to write.** Read `trax.metadata` through `IDataContext` if you must; never add
  your own entities to Trax's context or tables to the `trax` schema.

## Owner-scoped contexts

A query filter that needs the caller cannot live on a pooled context, which is built from its options alone.
[Scope a data context to the caller](https://traxsharp.net/docs/effect/scope-a-data-context-to-the-caller) registers
one instead: the caller behind an interface of the app's own (bound over `TraxCaller`), an
`AddDbContextFactory<T>(..., ServiceLifetime.Scoped)` rather than `AddDomainDataContext`, a constructor marked
`[ActivatorUtilitiesConstructor]` next to an options-only one that sees no rows, and the interface resolved from the
scoped factory. A singleton factory cannot resolve the scoped caller; two constructors without the attribute throw
"Multiple constructors accepting all given argument types have been found". Every `IgnoreQueryFilters()` is reported
by the [owner-scope census](https://traxsharp.net/docs/reference/architecture-guards#the-owner-scope-census) unless
it is allowlisted with a reason. The [Bookworm sample](https://traxsharp.net/docs/samples/bookworm) is the working
example.

## Query models

`[TraxQueryModel]` serves an entity under `discover`
([Expose an entity as a query model](https://traxsharp.net/docs/api/expose-an-entity-as-a-query-model)):

- Name the **concrete** context: `AddTraxGraphQL(graphql => graphql.AddDbContext<ShopDbContext>())`. The pooled
  factory `AddDomainDataContext` registers is enough.
- The entity needs `[TraxAuthorize]` or `[TraxAllowAnonymous]`, and so does every entity it reaches through a
  navigation that is not itself a query model, or the host refuses to start
  ([Authorization](https://traxsharp.net/docs/sdk-reference/graphql-api/query-models#authorization)).
- `[TraxAuthorize]` gates the type, not the rows. Rows a caller may not see need a query filter on an owner-scoped
  context.
- The rest of the GraphQL side (auth schemes, registration order, error codes) is in `trax-expose-over-api`.

## Known mistakes

- **`dotnet ef migrations add` for Trax's tables**, or an EF migration that touches the `trax` schema. Trax's schema
  comes only from its own scripts, applied by the provider. Point `dotnet ef` at your context with `--context`.
- **Letting `dotnet ef` start `Program.cs`.** `UsePostgres` migrates Trax's schema while services are registered,
  so without a design-time factory the tools need a live database and migrate it. Add the factory.
- **No `MigrationsHistoryTable(..., "<schema>")`.** The history table goes to the first schema on the `search_path`
  (`public`, or `trax` when the database user is named `trax`), and contexts that do the same share it.
- **Treating `EnsureSchemaCreatedAsync` as a migrator.** It never adds a column to a table that exists. Move to
  migrations before changing a shipped table.
- **`SkipMigrations()` after `UsePostgres`.** The migration already ran; it changes nothing. It also exists only in
  the Postgres package: on SQLite use `TRAX_MIGRATIONS=skip`. `SkipMigrations()` on a process started with
  `--trax-migrate` refuses to start.
- **`MigrateAsync()` at startup on a host with replicas.** Every replica migrates on every start. Use
  `MigrateOnDeploy` and one migrate step.
- **`MigrateOnDeploy<T>()` with no factory.** It needs `IDbContextFactory<T>` registered (`AddDomainDataContext` or
  `AddDbContextFactory` does it) and throws naming the registration otherwise.
- **Injecting the concrete context** in a junction or service. Inject `I{Name}DbContext`; the concrete type is for
  `AddDbContext<T>()` on the GraphQL builder and for tools.
- **Pointing the app's context at Trax's SQLite file**, or at the same in-memory name, and calling `EnsureCreated()`.
  It sees Trax's tables and creates none of yours. Give the app its own file.
- **A schema on SQLite or InMemory.** The schema is applied only on Npgsql. Code that names `shop.orders` in raw SQL
  works on Postgres only.
- **Raw SQL written against SQLite and run on Postgres**, or the reverse. Enums and JSON are stored differently.
- **Testing migrations or batch updates on InMemory.** It has neither. Run those tests on Postgres.

## Read next

- [DomainDataContext](https://traxsharp.net/docs/sdk-reference/configuration/domain-data-context): the members and
  what each registration adds.
- [TraxMigrate](https://traxsharp.net/docs/sdk-reference/configuration/trax-migrate): `--trax-migrate`,
  `TRAX_MIGRATIONS` and `RunTraxAsync`.
- [Schema migrations](https://traxsharp.net/docs/reference/schema-migrations): what each Trax migration changes.
- [Migrate the shop's schema](https://traxsharp.net/docs/book/deploy/migrate-the-shops-schema): the book moves a real
  app to migrations.
- What a run records, and reading `trax.metadata` and `trax.log`: `trax-add-effects`.
