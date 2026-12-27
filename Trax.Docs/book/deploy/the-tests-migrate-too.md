---
title: "20.5 The tests migrate too"
description: "Chapter 20 of the Trax book, section 5: The tests migrate too."
type: tutorial
area: general
parent: "20. Deploy"
grand_parent: The Trax book
nav_order: 5
snippet_context: none
follows: book/deploy/the-worker
---

# 20.5 The tests migrate too

The test database is migrated as the hub's is, so the tests run against the schema the migrations
build, and a model change without a migration fails them.

`tests/Shopfront.Tests/TestDatabase.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/TestDatabase.cs
using Microsoft.EntityFrameworkCore;
using Shopfront.Data;
using Trax.Api.Auth;

namespace Shopfront.Tests;

// The tests' own database, beside the application's, so a test never touches its rows.
internal static class TestDatabase
{
    public const string ConnectionString =
        "Host=localhost;Database=shopfront_tests;Username=postgres;Password=shopfront";

    // A context for a caller; staff, who read every order, unless the test says otherwise.
    public static ShopfrontDbContext NewContext(TraxCaller? caller = null) =>
        new(Options(ConnectionString), caller ?? TestCaller.Staff);

    // A context built with no caller, as the EF tools build it: it sees no orders.
    public static ShopfrontDbContext NobodysContext() => new(Options(ConnectionString));

    public static DbContextOptions<ShopfrontDbContext> Options(string connectionString) =>
        new DbContextOptionsBuilder<ShopfrontDbContext>().UseNpgsql(connectionString).Options;

    // Drops the database and migrates a new one, as the hub does: the seeded catalogue, and no
    // orders or runs.
    public static async Task Reset(string connectionString = ConnectionString)
    {
        var db = new ShopfrontDbContext(Options(connectionString), TestCaller.Staff);
        await using (db.ConfigureAwait(false))
        {
            await db.Database.EnsureDeletedAsync().ConfigureAwait(false);
            await db.Database.MigrateAsync().ConfigureAwait(false);
        }
    }

    public static async Task<int> StockOf(string sku)
    {
        var db = NewContext();
        await using (db.ConfigureAwait(false))
        {
            return await db
                .Products.Where(p => p.Sku == sku)
                .Select(p => p.Stock)
                .SingleAsync()
                .ConfigureAwait(false);
        }
    }
}
```

The returns features' hub gets its database the same way, migrated rather than created. Its
people sign in with tokens from the hub's own Development issuer, `TraxDevTokenIssuer`, which
`AddTraxJwtAuth` registers in Development:

`tests/Shopfront.Tests/FeatureHooks.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/FeatureHooks.cs
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Trax.Api.Auth.Jwt;
using Trax.Core.Extensions;
using Trax.StateMachine;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Gherkin.Reqnroll;

namespace Shopfront.Tests;

// Starts the hub once for the features and points the Trax bindings at it. Every person of every
// scenario signs in as a user of their own, so no scenario sees another's returns.
[Binding]
public sealed class FeatureHooks
{
    // A database of their own, new for each run: the other tests drop theirs before each test,
    // which would pull it out from under a running hub.
    private const string Database =
        "Host=localhost;Database=shopfront_features;Username=postgres;Password=shopfront";

    private static WebApplicationFactory<Program>? hub;

    [BeforeTestRun]
    public static async Task StartTheHub()
    {
        await TestDatabase.Reset(Database).ConfigureAwait(false);

        hub = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development").UseSetting("ConnectionStrings:Shopfront", Database)
        );
        var client = hub.CreateClient();
        var features = Path.Combine(AppContext.BaseDirectory, "features");
        // The hub runs only the documents it registered, so the bindings send each step by the
        // persisted id the storefront's client manifest holds for it.
        var manifest = ClientManifest.Read(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "manifest.json"))
                .ConfigureAwait(false)
        );

        // The lexicon is read with the trains' records, as the hub reads them.
        var lexicon = Lexicon
            .ReadDirectory(
                features,
                [typeof(Shopfront.Trains.ReturnOrder.IReturnOrderTrain).Assembly]
            )
            .NotNull();

        var tokens = hub.Services.GetRequiredService<TraxDevTokenIssuer>();
        TraxFeatures.Configure(trax =>
        {
            trax.Host = hub.Services;
            trax.Client = client;
            trax.Glossary = lexicon.GlossaryOrThrow();
            trax.Manifest = manifest;
            trax.Credential = (actor, person, scenario) =>
                new FeatureCredential(
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Authorization"] =
                            "Bearer " + tokens.Mint(UserOf(person, scenario), actor.Roles[0]),
                    }
                );
        });
    }

    // The hub hands every job to the worker, and these tests start none: a scenario that waits for
    // the check's answer runs in memory only (ReturnFeaturesTests).
    [BeforeScenario("in-memory")]
    public void InMemoryOnly() =>
        Assert.Ignore("Runs in memory only: no worker answers the check here.");

    [AfterTestRun]
    public static async Task StopTheHub()
    {
        if (hub is not null)
            await hub.DisposeAsync().ConfigureAwait(false);
    }

    // A user of the person's own in this scenario. A token's name is letters, digits and dashes,
    // and the scenario's id holds its title, so the id goes in as a hash.
    private static string UserOf(string person, string scenario) =>
        $"{person}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scenario)))[..16]}";
}
```

The architecture guards check the same in CI, without a database: a context listed in
`MigrationContexts` must match its latest migration. The census builds the model with the
constructor that takes only options, the one the EF tools use.

`tests/Shopfront.Tests/ArchitectureGuards.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/ArchitectureGuards.cs
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Shopfront.Data;
using Shopfront.Data.Models;
using Shopfront.Trains.PlaceOrder;
using Trax.Api.Auth;
using Trax.Core.Testing;
using Trax.Core.Testing.Fixtures;
using Trax.Effect.Data.Testing;
using Trax.Mediator.Testing;

namespace Shopfront.Tests;

// The guard fixtures this project adopts, one nested class each, so the file holds one type.
public static class ArchitectureGuards
{
    [TestFixture]
    public sealed class ShopfrontTrainGuards : TrainGuardFixture
    {
        protected override IReadOnlyList<Assembly> TrainAssemblies =>
            [typeof(IPlaceOrderTrain).Assembly];
    }

    [TestFixture]
    public sealed class ShopfrontHygieneGuards : HygieneGuardFixture;

    [TestFixture]
    public sealed class ShopfrontDataLayerGuards : DomainDataLayerGuardFixture
    {
        protected override ArchitectureGuardOptions Options =>
            new() { SourceScanRoots = ["Shopfront.Core/Data"] };

        protected override IReadOnlyList<Type> DomainContexts => [typeof(ShopfrontDbContext)];

        // The contexts EF migrations keep: each model must match its latest migration.
        protected override IReadOnlyList<Type> MigrationContexts => [typeof(ShopfrontDbContext)];

        // The model, built with no database and no caller, for the census to read.
        protected override IReadOnlyList<IReadOnlyModel> OwnerScopedModels
        {
            get
            {
                var options = new DbContextOptionsBuilder<ShopfrontDbContext>()
                    .UseNpgsql("Host=localhost;Database=model_only")
                    .Options;
                using var context = new ShopfrontDbContext(options);
                return [context.Model];
            }
        }

        protected override OwnerScopeCensusOptions OwnerScope =>
            new()
            {
                OwnerType = typeof(Order),
                PrincipalAccessorType = typeof(TraxCaller),
                OwnerIdProperties = new HashSet<string>(StringComparer.Ordinal)
                {
                    nameof(Order.CustomerId),
                },
            };
    }
}
```

Start the hub and worker with RabbitMQ running, and both log that they joined it:

```text
info: Trax.Effect.Broadcaster.RabbitMQ.RabbitMqTrainEventReceiver[0]
      RabbitMQ receiver started on exchange trax.lifecycle, queue amq.gen-cr_Uh-wKacH-AdfGlPjXyA.
```

```bash
dotnet test
```

```text
Passed!  - Failed:     0, Passed:    76, Skipped:     0, Total:    76 - Shopfront.Tests.dll (net10.0)
```

## SDK Reference

> [Deployment topologies](/docs/reference/deployment-topologies) | [Move a domain data context to EF migrations](/docs/effect/move-a-domain-data-context-to-ef-migrations) | [UseRabbitMq](/docs/sdk-reference/configuration/use-rabbit-mq) | [AddTraxHealthChecks](/docs/sdk-reference/scheduler-api/add-trax-health-checks) | [AddTraxHealthCheck](/docs/sdk-reference/graphql-api/add-trax-health-check) | [Health and liveness](/docs/scheduler/health-and-liveness) | [Startup refusals](/docs/security/startup-refusals) | [UseTraxApiDashboard](/docs/sdk-reference/api-dashboard/use-trax-api-dashboard)

---

Next: [20.6 Describe the deployment](/docs/book/deploy/describe-the-deployment)
