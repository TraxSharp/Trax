---
title: "20.4 The worker"
description: "Chapter 20 of the Trax book, section 4: The worker."
type: tutorial
area: general
parent: "20. Deploy"
grand_parent: The Trax book
nav_order: 4
snippet_context: none
follows: book/deploy/the-hub
---

# 20.4 The worker

`Shopfront.Worker/Program.cs`:

```csharp compile=worker file=Shopfront.Worker/Program.cs
using Shopfront;
using Shopfront.Extensions;
using Shopfront.Staff;
using Shopfront.Suppliers;
using Trax.Api.Auth;
using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Mediator.Extensions;
using Trax.Scheduler.Extensions;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("Shopfront")
    ?? throw new InvalidOperationException("ConnectionStrings:Shopfront is not set.");

builder.Services.AddShopfront(connectionString);

// The trains ask who the caller is. On the worker nobody is, and that is the answer they get.
builder.Services.AddTraxPrincipalAccessor();

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects =>
            effects
                .UsePostgres(connectionString)
                // The runs this worker executes reach the hub's subscriptions over RabbitMQ, read
                // from RabbitMq:* as the hub reads it.
                .UseBroadcaster(broadcaster => broadcaster.UseRabbitMq(builder.Configuration))
                .RecordRuns(junctionData: true)
                .AddLifecycleHook<StaffFailureHook>()
        )
        .AddMediator(mediator =>
            mediator
                .ScanAssemblies(typeof(ManifestNames).Assembly)
                // The hub authorized every job this worker runs before it was queued.
                .AllowMissingAuthorizationService()
        )
);
builder.Services.AddTraxWorker(worker => worker.WorkerCount = 2);

// Live while the process answers; a worker runs no dispatcher to check.
builder.Services.AddTraxHealthChecks();

var app = builder.Build();
app.MapTraxHealthChecks();

// Takes this process's fake supplier down, or brings it back. The restock runs here, so its
// supplier is this process's, and the switch has to be here too.
if (app.Environment.IsDevelopment())
{
    app.MapPost(
        "/dev/supplier/{state}",
        (string state, FakeSupplier supplier) =>
        {
            supplier.IsDown = string.Equals(state, "down", StringComparison.Ordinal);
            return Results.NoContent();
        }
    );
}

// Serves; or reports what the worker needs from its deployment (--trax-export-deploy) and exits.
await app.RunTraxAsync(args).ConfigureAwait(false);
```

The worker publishes the events of every run it executes, signed with the same
`RabbitMq:SigningKey` as the hub, and reads the broker from configuration the same way. It ends
with `RunTraxAsync` in place of `app.RunAsync()`: started with `--trax-export-deploy`, it reports
what it needs from its deployment and exits, and a worker that called `app.RunAsync()` would serve
instead, so `trax deploy` could not ask it.

Its connection strings and key moved to `appsettings.Development.json`, as the hub's did. No launch
profile sets the worker's environment, so run it locally in Development:

```bash
dotnet run --project Shopfront.Worker --urls http://localhost:5081 --environment Development
```

A worker runs no dispatcher, so the same `AddTraxHealthChecks` makes its `/health/live` say only
that the process answers. `trax deploy` does not call it: the worker serves no GraphQL, so its
report names no health route, and on a cluster its pod gets no probe at all. A worker that is stopped finishes the run it is in, for up to 30 seconds, then gives up on it; a
worker that dies leaves its run for the hub to fail, as chapter 11 showed. A release does not stop
it mid-run: it drains first (20.7).

`Shopfront.Worker/Shopfront.Worker.csproj`:

```xml file=Shopfront.Worker/Shopfront.Worker.csproj
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>Shopfront</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\Shopfront.Core\Shopfront.Core.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Trax.Effect.Broadcaster.RabbitMQ" />
    <PackageReference Include="Trax.Effect.JunctionProvider.Logging" />
    <PackageReference Include="Trax.Effect.JunctionProvider.Progress" />
    <PackageReference Include="Trax.Effect.Provider.Parameter" />
    <PackageReference Include="Trax.Scheduler" />
  </ItemGroup>
</Project>
```

`Shopfront.Worker/appsettings.json`:

```json file=Shopfront.Worker/appsettings.json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  }
}
```

`Shopfront.Worker/appsettings.Development.json`:

```json file=Shopfront.Worker/appsettings.Development.json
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

> [Deployment topologies](/docs/reference/deployment-topologies) | [Move a domain data context to EF migrations](/docs/effect/move-a-domain-data-context-to-ef-migrations) | [UseRabbitMq](/docs/sdk-reference/configuration/use-rabbit-mq) | [AddTraxHealthChecks](/docs/sdk-reference/scheduler-api/add-trax-health-checks) | [AddTraxHealthCheck](/docs/sdk-reference/graphql-api/add-trax-health-check) | [Health and liveness](/docs/scheduler/health-and-liveness) | [Startup refusals](/docs/security/startup-refusals) | [UseTraxApiDashboard](/docs/sdk-reference/api-dashboard/use-trax-api-dashboard)

---

Next: [20.5 The tests migrate too](/docs/book/deploy/the-tests-migrate-too)
