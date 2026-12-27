---
title: "20.3 The hub"
description: "Chapter 20 of the Trax book, section 3: The hub."
type: tutorial
area: general
parent: "20. Deploy"
grand_parent: The Trax book
nav_order: 3
snippet_context: none
follows: book/deploy/migrate-the-shops-schema
---

# 20.3 The hub

`Shopfront.Hub/Program.cs`:

```csharp compile=app file=Shopfront.Hub/Program.cs
using Shopfront;
using Shopfront.Auth;
using Shopfront.Data;
using Shopfront.Extensions;
using Shopfront.Staff;
using Shopfront.Trains.LowStockCheck;
using Shopfront.Trains.Restock;
using Shopfront.Trains.StockReport;
using Trax.Api.Auth.Jwt;
using Trax.Api.Dashboard.Extensions;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Effect.Models.Manifest;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.Scheduling;
using Trax.StateMachine.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");

builder.Services.AddShopfront(connectionString);

// Tokens from Auth:Authority for Auth:Audience; in Development, from the hub's own /dev/token.
builder.Services.AddTraxJwtAuth(builder.Configuration, builder.Environment);
builder.Services.AddAuthorization();

// The storefront is served from another origin, which the browser asks the hub to allow.
builder.Services.AddCors(cors =>
    cors.AddDefaultPolicy(policy =>
        policy
            .WithOrigins(
                builder.Configuration["Storefront:Origin"]
                    ?? throw new InvalidOperationException("Storefront:Origin is not set.")
            )
            .AllowAnyHeader()
            .AllowAnyMethod()
    )
);

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects =>
            effects
                .UsePostgres(connectionString)
                // A deploy's migrate step brings the shop's schema up to date; in Development the
                // hub does it before it serves.
                .Migrate<ShopfrontDbContext>(atStartInDevelopment: true)
                // What the worker runs reaches the hub's subscriptions, and the other way round:
                // the broker and the key every process signs its events with, from RabbitMq:*.
                .UseBroadcaster(broadcaster => broadcaster.UseRabbitMq(builder.Configuration))
                .RecordRuns(junctionData: true)
                .AddLifecycleHook<StaffFailureHook>()
        )
        // Checkout and the parcel are classes in the library. Returns are derived from
        // features/ by trax machine from-gherkin, which writes machines/from-features; the
        // build copies it to machines/ beside the hub.
        .AddStateMachines(
            machines => machines.ServeFeatures("machines", typeof(ManifestNames).Assembly),
            typeof(ManifestNames).Assembly
        )
        .AddMediator(typeof(ManifestNames).Assembly)
        .AddScheduler(scheduler =>
            // The hub hands every job to the worker through Postgres and runs none itself. In
            // Development, retries come seconds apart and a dead worker's run is given up on
            // after a minute, to be watched.
            scheduler
                .QueueForWorkers()
                .FastInDevelopment()
                .Schedule<IStockReportTrain>(
                    ManifestNames.StockReport,
                    new StockReportInput(),
                    Cron.Daily(hour: 2),
                    options =>
                        options
                            // The shop's holidays: no count, and none the morning after.
                            .Exclude(
                                Exclude.Dates(new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 1))
                            )
                            .OnMisfire(MisfirePolicy.DoNothing)
                            .Variance(TimeSpan.FromMinutes(10))
                )
                .ThenInclude<ILowStockCheckTrain>(
                    ManifestNames.LowStockCheck,
                    new LowStockCheckInput { Threshold = 3 }
                )
                .Schedule<IRestockTrain>(
                    ManifestNames.Restock,
                    new RestockInput { Threshold = 3 },
                    builder.Environment.IsDevelopment() ? Every.Minutes(1) : Every.Hours(1),
                    options => options.MaxRetries(2)
                )
        )
);

builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .AddDbContext<ShopfrontDbContext>()
        .ExposeOperationQueries()
        .ExposeOperationMutations()
        .GateOperations(roles: Roles.Staff)
        .UsePersistedOperations(persisted =>
            persisted
                .SingleNode()
                // Only registered documents run, and introspection with them. In Development,
                // PersistedOperations:Require=false lets text run too, for tests and exploring.
                .RequirePersistedOutsideDevelopment(builder.Environment, builder.Configuration)
                // The storefront's documents, which trax client writes and the build copies here.
                .ClientDocuments(Path.Combine(AppContext.BaseDirectory, "trax.documents.json"))
        )
);

// Liveness: the scheduler is still dispatching. Readiness: the database answers, and how the
// runs are going.
builder.Services.AddTraxHealthChecks().AddTraxHealthCheck(tags: "ready");

var app = builder.Build();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
app.UseTraxApiDashboard(dashboard => dashboard.AllowAnonymousShell());
app.MapTraxHealthChecks();
app.MapTraxDevTokens();

// Serves; or writes the client manifest (--trax-export-client), reports what the hub needs from
// its deployment (--trax-export-deploy), migrates (--trax-migrate), or drains and resumes the
// hosts (--trax-drain, --trax-resume), and exits.
await app.RunTraxAsync(args).ConfigureAwait(false);
```

What changed:

- **The shop's schema is migrated, not created.** `Migrate<ShopfrontDbContext>(atStartInDevelopment:
  true)` replaces `EnsureSchemaCreatedAsync`. In Development the hub applies the migrations as it
  starts, before it serves, as `dotnet run` and the tests start it. Deployed, it does not: the
  deploy's migrate step starts the new version's image once with `--trax-migrate`, migrates Trax's
  tables and the shop's, and exits before any process of that version starts (20.7).
- **`UseBroadcaster(b => b.UseRabbitMq(builder.Configuration))`.** Until now the hub's
  subscriptions heard only about runs the hub executed itself. `runProgress` for a queued run, and
  the console's live views of the worker's runs, need the worker to tell the hub, and RabbitMQ
  carries it. A machine's changes travel through Postgres and do not need it. Everything is read
  from configuration: `ConnectionStrings:RabbitMq`, a URI, in Development; deployed,
  `RabbitMq:Host`, `RabbitMq:UserName` and `RabbitMq:Password` apart, so a generated password with
  a `/` or an `@` in it reaches the broker as it is.
- **A signing key, `RabbitMq:SigningKey`.** Every process on the exchange signs what it publishes
  with it and drops anything not signed with it, so a process that reaches the broker without the
  key cannot put events in front of the hub's subscribers. `UseRabbitMq` refuses to start without
  one. `appsettings.Development.json` holds a demo key, which says in its own text that it is not
  for production.
- **`RabbitMq:AllowInsecureTransport`.** `UseRabbitMq` refuses a plain `amqp://` broker that is not
  on this machine. The deployment sets it for the broker `trax deploy` runs beside the hub on the
  app's own network (20.6); anything but the text `true` keeps cleartext refused.
- **Health checks.** `AddTraxHealthChecks` adds liveness, which fails when the scheduler has
  stopped dispatching, the thing a restart fixes. `AddTraxHealthCheck(tags: "ready")` adds
  readiness, `Degraded` when dead letters wait or runs keep failing: what an alert watches.
  `MapTraxHealthChecks` serves them on `/health/live` and `/health/ready`, anonymous, with the
  status alone. `trax deploy` probes `/health/live`; point your monitoring at `/health/ready`.
- **`RunTraxAsync`** already ended the hub for `trax client`. It also answers each step of a
  deploy: `--trax-export-deploy` reports what the hub needs from its deployment, `--trax-migrate`
  migrates, and `--trax-drain` and `--trax-resume` hold and release every host's new work around
  a release.
- **The connection strings moved to `appsettings.Development.json`.** Deployed, they come from the
  environment, and a broker URI left in `appsettings.json` would win over the broker's parts.

`Shopfront.Hub/Shopfront.Hub.csproj`:

```xml file=Shopfront.Hub/Shopfront.Hub.csproj
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>Shopfront</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <!-- The host tests start the hub. -->
    <InternalsVisibleTo Include="Shopfront.Tests" />
  </ItemGroup>

  <ItemGroup>
    <!-- The machines trax machine from-gherkin derives from ../features, as committed. The hub
         serves them from machines/ beside it, and refuses to start if they disagree. -->
    <None
      Include="..\machines\from-features\*"
      LinkBase="machines"
      CopyToOutputDirectory="PreserveNewest"
    />
  </ItemGroup>

  <ItemGroup>
    <!-- The storefront's documents, registered at start. trax client writes the file. -->
    <None
      Include="..\web\src\trax\trax.documents.json"
      Link="trax.documents.json"
      CopyToOutputDirectory="PreserveNewest"
      Condition="Exists('..\web\src\trax\trax.documents.json')"
    />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Shopfront.Core\Shopfront.Core.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Trax.Api.Auth.Jwt" />
    <PackageReference Include="Trax.Api.Dashboard" />
    <PackageReference Include="Trax.Api.GraphQL" />
    <PackageReference Include="Trax.Api.GraphQL.PersistedOperations" />
    <PackageReference Include="Trax.Effect.Broadcaster.RabbitMQ" />
    <PackageReference Include="Trax.Effect.JunctionProvider.Logging" />
    <PackageReference Include="Trax.Effect.JunctionProvider.Progress" />
    <PackageReference Include="Trax.Effect.Provider.Parameter" />
    <PackageReference Include="Trax.Scheduler" />
  </ItemGroup>
</Project>
```

`Shopfront.Hub/appsettings.json`:

```json file=Shopfront.Hub/appsettings.json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning",
      "Trax.Effect.JunctionProvider.Logging.Services.JunctionLoggerProvider.JunctionLoggerProvider": "Debug"
    }
  },
  "Storefront": {
    "Origin": "http://localhost:5173"
  },
  "AllowedHosts": "*"
}
```

`Shopfront.Hub/appsettings.Development.json`:

```json file=Shopfront.Hub/appsettings.Development.json
{
  "ConnectionStrings": {
    "Shopfront": "Host=localhost;Database=shopfront;Username=postgres;Password=shopfront",
    "RabbitMq": "amqp://guest:guest@localhost:5672"
  },
  "RabbitMq": {
    "SigningKey": "c2hvcGZyb250LWRldmVsb3BtZW50LWJyb2FkY2FzdC1rZXktZG8tbm90LXVzZS1pbi1wcm9kdWN0aW9u"
  }
}
```

## SDK Reference

> [Deployment topologies](/docs/reference/deployment-topologies) | [Move a domain data context to EF migrations](/docs/effect/move-a-domain-data-context-to-ef-migrations) | [UseRabbitMq](/docs/sdk-reference/configuration/use-rabbit-mq) | [Migrate](/docs/sdk-reference/configuration/trax-migrate) | [AddTraxHealthChecks](/docs/sdk-reference/scheduler-api/add-trax-health-checks) | [AddTraxHealthCheck](/docs/sdk-reference/graphql-api/add-trax-health-check) | [Health and liveness](/docs/scheduler/health-and-liveness) | [Startup refusals](/docs/security/startup-refusals) | [UseTraxApiDashboard](/docs/sdk-reference/api-dashboard/use-trax-api-dashboard)

---

Next: [20.4 The worker](/docs/book/deploy/the-worker)
