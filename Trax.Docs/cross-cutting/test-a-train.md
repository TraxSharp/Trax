---
title: Test a train with in-memory effects
description: "Run a train in a test through ITrainBus on a container with the in-memory data provider, assert its output or exception, and read the run's Metadata row."
type: how-to
area: testing
nav_order: 2
source:
  - Trax.Effect/src/Trax.Effect.Data.InMemory/Extensions/ServiceExtensions.cs
---

# Test a train with in-memory effects

A train test builds a container with the same Trax registration as `Program.cs`, swaps the data
provider for `UseInMemory()` and the application's outside dependencies for fakes, and runs the
train through `ITrainBus` the way the application does. The junctions run for real. For a test
of one junction on its own, see [Unit-test a junction](/docs/cross-cutting/testing).

## Build the container

Register logging, the fakes, and Trax with the in-memory provider (package
`Trax.Effect.Data.InMemory`). `AddMediator` takes the assembly that holds the trains, as in
`Program.cs`:

```csharp compile
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;
using Trax.Mediator.Services.TrainBus;

var services = new ServiceCollection();
services.AddLogging();
services.AddSingleton<IUserRepository, FakeUserRepository>();
services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UseInMemory())
        .AddMediator(typeof(CreateUserTrain).Assembly)
);

await using var provider = services.BuildServiceProvider();
var bus = provider.GetRequiredService<ITrainBus>();

var user = await bus.RunAsync<User>(new CreateUserRequest { Email = "test@example.com" });
```

In an NUnit fixture, build the container in `[SetUp]` and dispose it in `[TearDown]`, so each test
starts on an empty store: every `UseInMemory()` call creates its own, which every scope of that
container shares.

## Assert the output or the exception

`RunAsync<TOut>` returns the train's output. When a junction throws, the train stops and
`RunAsync` throws that exception, so a failing run is asserted with `Assert.ThrowsAsync`:

```csharp fragment
Assert.ThrowsAsync<ValidationException>(
    () => bus.RunAsync<User>(new CreateUserRequest { Email = "taken@example.com" })
);
```

## Read the run's record

Every run writes a `Metadata` row, which a test reads through the scoped `IDataContext`.
`Metadata.Name` is the full name of the train's interface. With
[`SaveTrainParameters()`](/docs/sdk-reference/configuration/save-train-parameters),
`Metadata.Input` holds the input as JSON, so a unique value in the input finds the run among any
others in the same container. The `trax-hub` template's train test does both:

```csharp from=Trax.Samples/templates/content/Trax.Samples.Hub/tests/Trax.Samples.Hub.Tests/IntegrationTests/HelloWorldTrainTests.cs
    [SetUp]
    public void BuildTheContainer()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UseInMemory().SaveTrainParameters())
                .AddMediator(typeof(HelloWorldTrain).Assembly)
        );
        _provider = services.BuildServiceProvider();
    }

    [TearDown]
    public async ValueTask DisposeTheContainer()
    {
        if (_provider is not null)
            await _provider.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task RunAsync_WithAName_CompletesAndIsRecorded()
    {
        // A name no other run uses, to find this run's record among any others.
        var name = Guid.NewGuid().ToString();
        var bus = _provider.NotNull().GetRequiredService<ITrainBus>();

        await bus.RunAsync<Unit>(new HelloWorldInput { Name = name });

        var scope = _provider.NotNull().CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        var data = scope.ServiceProvider.GetRequiredService<IDataContext>();
        var run = data
            .Metadatas.Where(m => m.Name == typeof(IHelloWorldTrain).FullName)
            .AsEnumerable()
            .SingleOrDefault(m => m.Input?.Contains(name, StringComparison.Ordinal) == true);

        Assert.That(run, Is.Not.Null, "every run of a train is recorded, with its input");
        Assert.That(run.NotNull().TrainState, Is.EqualTo(TrainState.Completed));
    }
```

A failed run's row has `TrainState.Failed`, and its `FailureJunction`, `FailureException` and
`FailureReason` say which junction threw and why. The columns are in
[Metadata](/docs/effect/metadata).

## Check what the host would refuse

A container built with `BuildServiceProvider()` starts no hosted service, so the checks the host
runs before it serves never run in it: a train whose chain cannot run passes its test and then
stops the app from starting. [`TrainTestHost`](/docs/sdk-reference/testing/mediator-testing)
(package `Trax.Mediator.Testing`) runs them in `Build()`, reading the chain of the train under
test, and validates scopes as a Development host does. A container built by hand runs them with
[`TraxCheck.RunAsync`](/docs/sdk-reference/configuration/trax-check):

```csharp fragment
await using var provider = services.BuildServiceProvider();
await TraxCheck.RunAsync(provider);
```

A hand-built container with `[TraxAuthorize]` trains and no API registered fails the
authorization registration check there, as a host with no API would; `TrainTestHost` adds the
mediator with `AllowMissingAuthorizationService()`, since the bus authorizes nothing.

For the whole app, `dotnet run -- --trax-check` runs every check the host runs and exits without
serving, non-zero with the refusal when there is one.

## Pick the data provider

The in-memory provider runs no SQL. When the code under test does, run the test on a provider
that does:

| The code under test uses | Provider |
|---|---|
| Model logic only, no queries | `UseInMemory()` |
| LINQ queries EF translates (`Where`, `OrderBy`, `Select`) | `UseInMemory()` or `UseSqlite(connectionString)` |
| Raw SQL (`ExecuteSqlRawAsync`, `Database.GetDbConnection()`) | `UseSqlite(connectionString)` or `UsePostgres(connectionString)` |
| Postgres features (`FOR UPDATE SKIP LOCKED`, advisory locks, `pg_class`) | `UsePostgres(connectionString)` |

A Postgres test needs a database of its own; [Test a host end to end](/docs/cross-cutting/e2e-testing#give-the-suite-its-own-database)
sets one up.

## SDK Reference

> [AddTrax / AddEffects](/docs/sdk-reference/configuration) | [UseInMemory](/docs/sdk-reference/configuration/use-in-memory) | [UseSqlite](/docs/sdk-reference/configuration/use-sqlite) | [AddMediator](/docs/sdk-reference/configuration/add-mediator) | [RunAsync](/docs/sdk-reference/mediator-api/i-train-bus) | [SaveTrainParameters](/docs/sdk-reference/configuration/save-train-parameters) | [TraxCheck](/docs/sdk-reference/configuration/trax-check) | [TrainTestHost](/docs/sdk-reference/testing/mediator-testing)
