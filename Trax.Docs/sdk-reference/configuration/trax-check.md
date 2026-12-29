---
title: TraxCheck
description: Reference for --trax-check and TraxCheck.RunAsync, which run every startup check a host runs and exit without serving, so a mis-wired app fails one command.
type: reference
area: data
parent: Configuration
grand_parent: SDK Reference
nav_order: 17
package: Trax.Effect
namespace: Trax.Effect.Configuration.Deploy
source:
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/TraxCheck.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/CheckServeGate.cs
  - Trax.Effect/src/Trax.Effect.Data/Extensions/TraxDeployExtensions.cs
---

# TraxCheck

Runs the checks a host runs before it serves, and nothing else. Start the app with `--trax-check` and it exits 0 when
the host would start, or prints the refusal and exits non-zero when it would not. Nothing listens and no database is
opened, so it works in a sandbox or a CI job with no services beside it.

## Signatures

```csharp fragment
namespace Trax.Effect.Configuration.Deploy;

public static class TraxCheck
{
    public const string Argument = "--trax-check";
    public static bool Requested { get; }
    public static bool RequestedIn(IReadOnlyList<string> args);
    public static Task RunAsync(IServiceProvider services, CancellationToken cancellationToken = default);
}
```

The process exits through `RunTraxAsync`, the same call that handles `--trax-migrate` and `--trax-export-deploy`
([TraxMigrate](/docs/sdk-reference/configuration/trax-migrate)).

## Members

| Member | What it is |
|---|---|
| `Argument` | `--trax-check`. A process started with it runs its startup checks and exits through `RunTraxAsync`. |
| `Requested` | Whether this process's command line contains `--trax-check`. |
| `RequestedIn(args)` | Whether `args` contain `--trax-check`. |
| `RunAsync(services)` | Runs every hosted service registered in `services` that is an `ITraxStartupCheck`, in registration order, as the host does before it starts, and throws the first refusal. Starts no other hosted service. |

## Behavior

The checks are the hosted services marked `ITraxStartupCheck`
([ClientManifest](/docs/sdk-reference/statemachine-api/client-manifest)), the same ones a deploy export runs: the
[startup chain check](/docs/core/startup-chain-check) and the `[TraxAuthorize]` registration check from `AddMediator`,
the GraphQL host's checks, the machine and decider checks, and the auth gates that refuse a demo key outside
Development. Every Trax startup validator carries it except the two that read the database or call a remote schema,
which only a host that serves runs.

| The process | What happens |
|---|---|
| started with `--trax-check`, every check passes | logs `Every startup check passed; this process does not serve.` and `RunTraxAsync` returns |
| started with `--trax-check`, a check refuses | the refusal escapes `RunTraxAsync` with its message, so the process ends non-zero |
| started with `--trax-check`, code calls `app.Run()` instead of `RunTraxAsync` | refuses to start, naming `RunTraxAsync` |

`UsePostgres` and `UseSqlite` open no database and migrate nothing in a checking process, as for a deploy export, and
`Migrate<TContext>(atStartInDevelopment: true)` does nothing. Code the app runs before `RunTraxAsync` still runs.

The environment is the host's own, so pass the one to check. A check in Production is the one that catches what only
Production refuses:

```bash
dotnet run -- --trax-check
dotnet run --no-launch-profile -- --trax-check --environment Production
```

`RunAsync` is public for a container a test builds itself. [TrainTestHost](/docs/sdk-reference/testing/mediator-testing)
calls it from `Build()`, and a test that builds its own `ServiceProvider` can call it the same way:

```csharp fragment
await using var provider = services.BuildServiceProvider();
await TraxCheck.RunAsync(provider);
```

## See also

- [Startup chain check](/docs/core/startup-chain-check)
- [DeployManifest](/docs/sdk-reference/configuration/deploy-manifest), whose export runs the same checks
- [Trax.Mediator.Testing](/docs/sdk-reference/testing/mediator-testing)
