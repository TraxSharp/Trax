# Trax.Samples.Hub

A [Trax](https://traxsharp.net/docs) server in one process: a GraphQL API over your trains, a
scheduler that runs them on a timer, and the Trax operations console. In Development it runs with no
database: the in-memory provider keeps every run in this process and loses it on restart. Set
`ConnectionStrings__Trax` to a Postgres connection string to keep them; anywhere but Development it
refuses to start without one, unless `Trax:AllowInMemory` is `true`.

| Path | What it is |
|---|---|
| `Program.cs` | The whole host, every registration commented with what it does and what fails without it |
| `Trains/HelloWorld/` | A `[TraxMutation]` train, also scheduled every 20 seconds |
| `Trains/Lookup/` | A `[TraxQuery]` train that returns typed output |
| `Data/` | Your application's own EF Core context, with one `[TraxQueryModel]` entity (`Note`) |
| `Auth/DemoKeys.cs` | The Development-only demo API keys: one for the trains, one for the console |
| `tests/Trax.Samples.Hub.Tests/` | NUnit tests: a junction, a train run through the bus, and the host started in Development and Production |
| `Directory.Packages.props` | Every package version, in one place |

## Run it

```bash
dotnet run
```

`dotnet run` starts in Development (from `Properties/launchSettings.json`) on
`http://localhost:5400`:

| URL | What |
|---|---|
| `http://localhost:5400/trax/graphql` | The GraphQL IDE |
| `http://localhost:5400/trax/dashboard` | The operations console: every run, the `hello-world` schedule, run or cancel. It asks for the operator key, `operator-key-do-not-use-in-production` |
| `http://localhost:5400/trax/health` | The health check |

Every operation needs the demo key:

```bash
curl -X POST http://localhost:5400/trax/graphql \
  -H 'Content-Type: application/json' \
  -H 'X-Api-Key: demo-key-do-not-use-in-production' \
  -d '{"query":"mutation { dispatch { helloWorld(input: { name: \"Trax\" }) { externalId metadataId } } }"}'
```

```graphql
query { discover { lookup(input: { id: "42" }) { id name createdAt } } }
query { discover { app { notes { nodes { id text } } } } }
```

Without the key, or with a wrong one, an operation answers with a `TRAX_AUTHORIZATION` error.

These inline documents, and the GraphQL IDE, work until the host serves a state machine. A host that
serves machines needs persisted operations, and in their strict mode (the default) every inline
document is refused with `PERSISTED_OPERATION_REQUIRED`, including the ones above and the calls in
`HostTests`. Clients then send the documents `trax client` generates, by id. Shadow mode,
`RequirePersisted(false)` with `LogNonPersistedRequests(true)`, keeps inline documents running while
you move them: see
[Serve features from the hub template](https://traxsharp.net/docs/statemachine/serve-features-from-the-hub-template#5-turn-on-persisted-operations).

## Run the tests

```bash
dotnet test tests/Trax.Samples.Hub.Tests
```

`UnitTests/` constructs a junction and calls `Run`. `IntegrationTests/HelloWorldTrainTests` runs
a train through `ITrainBus` and reads the record Trax kept of it. `IntegrationTests/HostTests`
starts the application in Development and in Production and checks what each one serves; it is
the test that fails when `Program.cs` stops starting. See
[Testing](https://traxsharp.net/docs/cross-cutting/testing).

To run only the checks the host runs before it serves (every train's chain, its authorization,
its registrations) without starting it, run it with `--trax-check`. It exits 0 when the host would
start and prints the refusal otherwise; add `--environment Production` for what only Production
refuses ([TraxCheck](https://traxsharp.net/docs/sdk-reference/configuration/trax-check)):

```bash
dotnet run -- --trax-check
```

## Add a train

A train is a chain of junctions; each junction takes one input and produces one output. Put each
train in its own folder under `Trains/`. `AddMediator(typeof(Program).Assembly)` registers every
train in this project, so there is nothing to add to `Program.cs` for it to exist.
[Organize trains in a project](https://traxsharp.net/docs/core/organize-trains) says where
each file goes; `HelloWorld` and `Lookup` follow it.

```csharp
// Trains/Shout/ShoutInput.cs and ShoutOutput.cs
namespace Trax.Samples.Hub.Trains.Shout;

public record ShoutInput
{
    public required string Text { get; init; }
}

public record ShoutOutput(string Text);
```

```csharp
// Trains/Shout/Junctions/UppercaseJunction.cs
using Trax.Effect.Services.EffectJunction;

namespace Trax.Samples.Hub.Trains.Shout.Junctions;

internal sealed class UppercaseJunction : EffectJunction<ShoutInput, ShoutOutput>
{
    public override Task<ShoutOutput> Run(ShoutInput input) =>
        Task.FromResult(new ShoutOutput(input.Text.ToUpperInvariant()));
}
```

```csharp
// Trains/Shout/ShoutTrain.cs
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.Hub.Trains.Shout.Junctions;

namespace Trax.Samples.Hub.Trains.Shout;

// partial: Trax writes IShoutTrain, the interface the mediator registers it under.
[TraxAuthorize(Roles = "User")]
[TraxQuery(Description = "Shouts the text back")]
public partial class ShoutTrain : ServiceTrain<ShoutInput, ShoutOutput>
{
    protected override Task<Either<Exception, ShoutOutput>> Junctions() =>
        Chain<UppercaseJunction>().Resolve();
}
```

Restart, and `query { discover { shout(input: { text: "hi" }) { text } } }` answers `HI`. The host
refuses to start if an exposed train has neither `[TraxAuthorize]` nor `[TraxAllowAnonymous]`, or
if a junction needs an input nothing before it produces.

To schedule a train, its input implements `IManifestProperties` (as `HelloWorldInput` does), and
`AddScheduler` in `Program.cs` gets another `.Schedule<IYourTrain>("your-id", input, Every.Minutes(5))`
or `Cron.Daily()`. See [Scheduling](https://traxsharp.net/docs/scheduler).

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

Trax creates and migrates its `trax` schema at startup. With Postgres the scheduler queues work in
the database and runs it on local workers, so `[TraxMutation]` without `GraphQLOperation.Run` (which
adds `mode: QUEUE`) works too, and several processes can share one database. See
[Data Persistence](https://traxsharp.net/docs/effect/effect-providers/data-persistence).

For one process on one machine with no database server, a SQLite file works too. Give the
application's own context a file of its own, not Trax's: see
[Switch a template to SQLite](https://traxsharp.net/docs/reference/switch-a-template-to-sqlite).

## Before deploying

Two things exist only in Development: the demo keys and the console. Started any other way
(`dotnet bin/.../Trax.Samples.Hub.dll`, a container), the application runs in Production, every
operation is refused and `/trax/dashboard` is a 404.

- Replace the demo keys with real credentials (`keys.AddHashed(...)` from a secret store, or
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
- [Getting Started](https://traxsharp.net/docs/getting-started): the same server built step by step from an empty folder
- [Registration Order](https://traxsharp.net/docs/reference/registration-order): what must come before what, and the startup errors
- [API](https://traxsharp.net/docs/api): queries, mutations, subscriptions
- [Samples](https://traxsharp.net/docs/samples): complete applications, one per feature
