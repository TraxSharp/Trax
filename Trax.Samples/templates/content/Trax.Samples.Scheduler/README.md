# Trax.Samples.Scheduler

A [Trax](https://traxsharp.net/docs) scheduler: it runs your trains on a timer and shows every run
in the Trax operations console. In Development it runs with no database: the in-memory provider
keeps every run in this process and loses it on restart. Set `ConnectionStrings__Trax` to a
Postgres connection string to keep them; anywhere but Development it refuses to start without one, unless `Trax:AllowInMemory` is `true`.

| Path | What it is |
|---|---|
| `Program.cs` | The whole host, every registration commented with what it does and what fails without it |
| `Trains/HelloWorld/` | A train that logs a greeting, scheduled every 20 seconds |
| `Auth/DemoKeys.cs` | The Development-only operator key the console asks for |
| `tests/Trax.Samples.Scheduler.Tests/` | NUnit tests: a train run through the bus, and the host started in Development and Production |
| `Directory.Packages.props` | Every package version, in one place |

## Run it

```bash
dotnet run
```

`dotnet run` starts in Development (from `Properties/launchSettings.json`). Open
`http://localhost:5401/trax/dashboard` for the operations console and paste the operator key,
`operator-key-do-not-use-in-production`, when it asks: the `hello-world` schedule, its next run,
every run so far, and buttons to run it now, disable it or cancel a run. The console logs
`Hello, Trax!` every 20 seconds.

## Run the tests

```bash
dotnet test tests/Trax.Samples.Scheduler.Tests
```

`IntegrationTests/HelloWorldTrainTests` runs the train through `ITrainBus` and reads the record
Trax kept of it. `IntegrationTests/HostTests` starts the application in Development and in
Production and checks that the console is served only in Development; it is the test that fails
when `Program.cs` stops starting. See [Testing](https://traxsharp.net/docs/cross-cutting/testing).

To run only the checks the host runs before it serves (every train's chain, its authorization,
its registrations) without starting it, run it with `--trax-check`. It exits 0 when the host would
start and prints the refusal otherwise; add `--environment Production` for what only Production
refuses ([TraxCheck](https://traxsharp.net/docs/sdk-reference/configuration/trax-check)):

```bash
dotnet run -- --trax-check
```

## Add a scheduled train

A train is a chain of junctions; each junction takes one input and produces one output. Put each
train in its own folder under `Trains/`. `AddMediator(typeof(Program).Assembly)` registers every
train in this project. A scheduled train's input implements `IManifestProperties`, so the
scheduler can store it.
[Organize trains in a project](https://traxsharp.net/docs/core/organize-trains) says where
each file goes; `HelloWorld` follows it.

```csharp
// Trains/Cleanup/CleanupInput.cs
using Trax.Effect.Models.Manifest;

namespace Trax.Samples.Scheduler.Trains.Cleanup;

public record CleanupInput : IManifestProperties
{
    public int OlderThanDays { get; init; } = 30;
}
```

```csharp
// Trains/Cleanup/Junctions/DeleteOldRowsJunction.cs
using Trax.Core.Functional;
using Trax.Effect.Services.EffectJunction;

namespace Trax.Samples.Scheduler.Trains.Cleanup.Junctions;

public class DeleteOldRowsJunction(ILogger<DeleteOldRowsJunction> logger)
    : EffectJunction<CleanupInput, Unit>
{
    public override Task<Unit> Run(CleanupInput input)
    {
        logger.LogInformation("Deleting rows older than {Days} days", input.OlderThanDays);
        return Task.FromResult(Unit.Default);
    }
}
```

```csharp
// Trains/Cleanup/CleanupTrain.cs
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.Scheduler.Trains.Cleanup.Junctions;

namespace Trax.Samples.Scheduler.Trains.Cleanup;

// partial: Trax writes ICleanupTrain, the interface Schedule<T> names.
public partial class CleanupTrain : ServiceTrain<CleanupInput, Unit>
{
    protected override Task<Either<Exception, Unit>> Junctions() =>
        Chain<DeleteOldRowsJunction>().Resolve();
}
```

Then schedule it in `Program.cs`, after the `hello-world` one (add
`using Trax.Samples.Scheduler.Trains.Cleanup;`):

```csharp
.Schedule<ICleanupTrain>("cleanup", new CleanupInput(), Cron.Daily(hour: 3))
```

Cron times are UTC. The host refuses to start when `Schedule<T>` names a train `AddMediator` did not
register, or when a junction needs an input nothing before it produces. See
[Scheduling](https://traxsharp.net/docs/scheduler) for dependent trains, retries and dead letters.

## Keep runs in Postgres

Start a database (`127.0.0.1` keeps it off your network):

```bash
docker run -d --name trax-db -p 127.0.0.1:5432:5432 \
  -e POSTGRES_USER=trax -e POSTGRES_PASSWORD=trax123 -e POSTGRES_DB=trax postgres:17
```

Point the project at it. `ConnectionStrings:Trax` set means Postgres; unset means in memory, which
the project allows only in Development. In `appsettings.Development.json` (create it), add
`"ConnectionStrings": { "Trax": "Host=localhost;Port=5432;Database=trax;Username=trax;Password=trax123" }`,
or set `ConnectionStrings__Trax` in the environment. The Postgres provider is already referenced.

Trax creates and migrates its `trax` schema at startup. With Postgres the manifests and runs
survive a restart, changes made from the console are kept, and several scheduler processes can
share the work. See
[Data Persistence](https://traxsharp.net/docs/effect/effect-providers/data-persistence).

For one process on one machine with no database server, a SQLite file works too: see
[Switch a template to SQLite](https://traxsharp.net/docs/reference/switch-a-template-to-sqlite).

## Before deploying

Two things exist only in Development: the operator key and the console. Started any other way
(`dotnet bin/.../Trax.Samples.Scheduler.dll`, a container), the application runs in Production:
the trains still run on schedule, every operation is refused, and `/trax/dashboard` is a 404.

- Replace the operator key with real credentials (`keys.AddHashed(...)` from a secret store, or
  `AddTraxJwtAuth`), then remove the `IsDevelopment()` check around `AddTraxApiKeyAuth`. See
  [API Security](https://traxsharp.net/docs/security/secure-a-graphql-host).
- Add a sign-in the browser carries (a cookie or OpenID Connect), choose who may load the console,
  `RequirePolicy("<policy>")` or `RequireRoles("<role>")`, in place of `AllowAnonymousShell()`,
  then remove the `IsDevelopment()` check around it. See
  [UseTraxApiDashboard](https://traxsharp.net/docs/sdk-reference/api-dashboard/use-trax-api-dashboard).
- Outside `dotnet run` the URL comes from `ASPNETCORE_URLS` (or `ASPNETCORE_HTTP_PORTS`), not
  `launchSettings.json`.
- To build a container image, no Dockerfile needed: `dotnet publish -t:PublishContainer`. It uses the
  ASP.NET runtime image, runs as that image's non-root user, listens on 8080 and is named after the
  project, lower-cased. Add `-p:ContainerRegistry=<registry>` to push it.

## Where to go next

- [Project Templates](https://traxsharp.net/docs/reference/templates): every file this template generated
- [Getting Started](https://traxsharp.net/docs/getting-started): a Trax server built step by step from an empty folder
- [Scheduling](https://traxsharp.net/docs/scheduler): cron and interval schedules, dependent trains, retries, dead letters
- [Registration Order](https://traxsharp.net/docs/reference/registration-order): what must come before what, and the startup errors
- [Samples](https://traxsharp.net/docs/samples): complete applications, one per feature
