---
title: Packages
description: "Every Trax NuGet package, grouped by layer: what it is for, the namespace to import, the methods it adds and which packages it needs beside it."
type: reference
area: general
nav_order: 3
---

# Packages

Trax ships as 49 NuGet packages from one repository, [TraxSharp/Trax](https://github.com/TraxSharp/Trax). Most applications install four or five of them. This page lists every one: what it is for, the namespace you import to use it, the methods it adds, and what it needs beside it.

Every package releases at the same version, so install them all at one version. The site is published from the latest release, and the nuget.org link shows that release and its dependencies.

## Requirements

Every library package targets `net10.0`, so every project that references one must target it too;
there is no `net8.0` or `net9.0` build. `Trax.Analyzers` and `Trax.Analyzers.Annotations` target
`netstandard2.0`, as Roslyn analyzers and their attributes do.

The packages depend on EF Core, Npgsql, HotChocolate and `Microsoft.Extensions.*`, and NuGet
resolves those. A project that also pins one of them directly has to pin at least the version Trax
was built against, or the restore fails with `NU1605` (`NU1109` under Central Package Management)
naming the package. The floors, from the repository's `Directory.Packages.props` at the release this
site was published from:

| Package | Minimum | Brought in by |
|---|---|---|
| `Microsoft.EntityFrameworkCore` (and `.Relational`, `.InMemory`, `.Sqlite`) | 10.0.12 | `Trax.Effect.Data` and the data providers |
| `Npgsql` | 10.0.3 | `Trax.Effect.Data` |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | 10.0.3 | `Trax.Effect.Data.Postgres` |
| `EFCore.NamingConventions` | 10.0.1 | `Trax.Effect.Data.Postgres` |
| `Microsoft.Extensions.DependencyInjection`, `.Logging` (and their `.Abstractions`) | 10.0.13 | `Trax.Effect` and up |
| Other `Microsoft.Extensions.*` | 10.0.12 | `Trax.Effect` and up |
| `HotChocolate.*` | 16.7.5 | `Trax.Api.GraphQL` |
| `Microsoft.AspNetCore.Authentication.JwtBearer`, `.OpenIdConnect` | 10.0.9 | `Trax.Api.Auth.Jwt`, `Trax.Api.Auth.Oidc` |

A release can raise them; the dependency list on each package's nuget.org page is authoritative.

## Which packages you need

Each layer depends on the one before it, and installing a package brings the layers below it with it. Pick the highest layer you need, then add one data provider.

| You want | Install |
|---|---|
| Typed pipelines only, no DI, no database | `Trax.Core` |
| Trains recorded in a database | `Trax.Effect` and one of `Trax.Effect.Data.Postgres`, `Trax.Effect.Data.Sqlite`, `Trax.Effect.Data.InMemory` |
| Dispatch by input type, startup chain checks | add `Trax.Mediator` |
| Cron and interval schedules, retries, dead letters | add `Trax.Scheduler` (needs a data provider; Postgres when several servers share the work) |
| A GraphQL API over your trains | add `Trax.Api.GraphQL`, plus an auth package such as `Trax.Api.Auth.ApiKey` or `Trax.Api.Auth.Jwt` |
| The operations console | add `Trax.Api.Dashboard` (a React app the host serves over its GraphQL API) |

A typical API host with a scheduler and the operations console:

```bash
dotnet add package Trax.Effect.Data.Postgres
dotnet add package Trax.Scheduler
dotnet add package Trax.Api.GraphQL
dotnet add package Trax.Api.Auth.ApiKey
dotnet add package Trax.Api.Dashboard
```

`Trax.Effect.Data.Postgres` brings `Trax.Effect.Data`, `Trax.Effect` and `Trax.Core`; `Trax.Scheduler` brings `Trax.Mediator`. The `using` lines each method needs are in the tables below.

## Namespaces a package imports for you

A package that a host wires up from (`AddTrax`, `UsePostgres`, `AddTraxGraphQL`, `UseTraxApiDashboard` and
the like) adds the namespaces of those methods as global usings, the way the SDK's implicit usings add `System`
and `Microsoft.AspNetCore.Builder`. `Program.cs` needs no `using` line for them. They are the namespaces in bold
in the tables below, and nothing else: the types a host uses as values (`Every`, `Cron`, `MisfirePolicy`,
`Machine<TState, TTrigger>`) keep their `using` lines, so a name of your own never collides with one Trax
imported.

A package's namespaces apply to every project that references it, directly or through another package, and
only where the SDK's implicit usings are on (`<ImplicitUsings>enable</ImplicitUsings>`, which every `dotnet new`
template sets). A `using` line for one of them still compiles. To turn them off in a project:

```xml
<PropertyGroup>
  <TraxImplicitUsings>false</TraxImplicitUsings>
</PropertyGroup>
```

`true` turns them on in a project that has the SDK's implicit usings off.

## Trax.Core

| Package | What it is for | Import | Pairs with |
|---|---|---|---|
| [Trax.Core](https://www.nuget.org/packages/Trax.Core) | Trains, junctions and chains: `Train<TIn, TOut>`, `Junction<TIn, TOut>`, `Chain`, `ShortCircuit`, `Resolve`, Memory. No DI container or database needed. See [Core](/docs/core). | `Trax.Core.Train`, `Trax.Core.Junction`, and `Trax.Core.Functional` for `Either` and `Unit` | Nothing. Every other Trax package builds on it. |
| [Trax.Core.Testing](https://www.nuget.org/packages/Trax.Core.Testing) | Architecture-guard infrastructure and hygiene checkers: `HygieneGuards`, `RepoConventionGuards`, `VocabularyGuards`, `GuardResult`. See [Architecture Guards](/docs/reference/architecture-guards). | `Trax.Core.Testing`, `Trax.Core.Testing.Guards`, `Trax.Core.Testing.Fixtures` | A test project. The other `*.Testing` guard packages build on it. |

## Trax.Effect

| Package | What it is for | Import | Pairs with |
|---|---|---|---|
| [Trax.Effect](https://www.nuget.org/packages/Trax.Effect) | `ServiceTrain<TIn, TOut>`, which records every run as a Metadata row; DI registration with `AddTrax`, `AddEffects`, `AddScopedTraxRoute` and the other lifetimes; `AddLifecycleHook`, `UseBroadcaster`, `SetEffectLogLevel`; the `[TraxAuthorize]` and `[TraxAllowAnonymous]` attributes. See [Effect](/docs/effect). | **`Trax.Effect.Extensions`** for the registration methods, `Trax.Effect.Services.ServiceTrain` for the base class, `Trax.Effect.Attributes` for the attributes | One data provider below, to persist the runs. |
| [Trax.Effect.Data](https://www.nuget.org/packages/Trax.Effect.Data) | The shared data layer behind the three providers: `IDataContext` over the Trax tables, `AddDataContextLogging`, `DomainDataContext` with `AddDomainDataContext` for your own schemas, and `MigrateOnDeploy` with `RunTraxAsync` for a deployment's migrate step. See [Domain Data Contexts](/docs/effect/effect-providers/domain-data-contexts) and [TraxMigrate](/docs/sdk-reference/configuration/trax-migrate). | **`Trax.Effect.Data.Extensions`** (`AddDataContextLogging`, `MigrateOnDeploy`, `RunTraxAsync`), **`Trax.Effect.Data.Services.DomainContext`** (`DomainDataContext`, `AddDomainDataContext`, `EnsureSchemaCreatedAsync`) | Comes with each provider; install it directly only for a library that defines a `DomainDataContext`. |
| [Trax.Effect.Data.Postgres](https://www.nuget.org/packages/Trax.Effect.Data.Postgres) | `UsePostgres(connectionString)` on the `AddEffects` builder, and `SkipMigrations()`. Persists runs to Postgres and applies the Trax schema migrations on startup. The production choice. See [Data Persistence](/docs/effect/effect-providers/data-persistence). | **`Trax.Effect.Data.Postgres.Extensions`** | `Trax.Effect`. Required by the scheduler when several servers share the work. |
| [Trax.Effect.Data.Sqlite](https://www.nuget.org/packages/Trax.Effect.Data.Sqlite) | `UseSqlite(connectionString)` on the `AddEffects` builder. For a single server or local development. See [UseSqlite](/docs/sdk-reference/configuration/use-sqlite). | **`Trax.Effect.Data.Sqlite.Extensions`** | `Trax.Effect`. |
| [Trax.Effect.Data.InMemory](https://www.nuget.org/packages/Trax.Effect.Data.InMemory) | `UseInMemory()` on the `AddEffects` builder. Runs are lost when the process exits. For tests and prototypes. See [UseInMemory](/docs/sdk-reference/configuration/use-in-memory). | **`Trax.Effect.Data.InMemory.Extensions`** | `Trax.Effect`. |
| [Trax.Effect.Data.Testing](https://www.nuget.org/packages/Trax.Effect.Data.Testing) | Data-layer architecture guards: `DataLayerGuards` and `DomainDataLayerGuardFixture` (one schema per context, contexts derive `DomainDataContext`, owner-scope filters). See [Architecture Guards](/docs/reference/architecture-guards). | `Trax.Effect.Data.Testing` | `Trax.Core.Testing`, in a test project. |
| [Trax.Effect.Decisions.SystemOne](https://www.nuget.org/packages/Trax.Effect.Decisions.SystemOne) | `AddNimbleDecider(...)`: answers a train's decisions with Bespoke Labs' open-weights Nimble, on a Nimble server you run. `AddSystemOneDecider(...)` does the same for Jev or another server that accepts the System One format. See [Decision Recording and Models](/docs/effect/decisions). | **`Trax.Effect.Decisions.SystemOne.Extensions`** | `Trax.Effect`. |
| [Trax.Effect.JunctionProvider.Logging](https://www.nuget.org/packages/Trax.Effect.JunctionProvider.Logging) | `AddJunctionLogger(serializeJunctionData)`: logs each junction's start, finish and duration. See [Junction Logger](/docs/effect/effect-providers/junction-logger). | **`Trax.Effect.JunctionProvider.Logging.Extensions`** | `Trax.Effect`. Junctions must derive `EffectJunction`. |
| [Trax.Effect.JunctionProvider.Progress](https://www.nuget.org/packages/Trax.Effect.JunctionProvider.Progress) | `AddJunctionProgress()`: writes the current junction to the Metadata row and checks for cancellation before each junction. See [Junction Progress](/docs/effect/effect-providers/junction-progress). | **`Trax.Effect.JunctionProvider.Progress.Extensions`** | `Trax.Effect` and a data provider, without which the host refuses to build. |
| [Trax.Effect.Provider.Json](https://www.nuget.org/packages/Trax.Effect.Provider.Json) | `AddJson()`: logs each tracked model's state as JSON while a train runs. For debugging. See [JSON Effect](/docs/effect/effect-providers/json-effect). | **`Trax.Effect.Provider.Json.Extensions`** | `Trax.Effect`. |
| [Trax.Effect.Provider.Parameter](https://www.nuget.org/packages/Trax.Effect.Provider.Parameter) | `SaveTrainParameters()`: serializes each train's input and output into its Metadata row, masking members marked `[TraxSensitive]`. See [Parameter Effect](/docs/effect/effect-providers/parameter-effect). | **`Trax.Effect.Provider.Parameter.Extensions`** | `Trax.Effect` and a data provider. |
| [Trax.Effect.Configuration.Aws](https://www.nuget.org/packages/Trax.Effect.Configuration.Aws) | `AddTraxAwsSecretsAsync()` on the host's configuration: reads its secrets from AWS Secrets Manager before the host is built, with the credentials the process already has (on EKS, the Pod Identity role `trax deploy` gives it). A host deployed to a kubernetes environment on EKS needs it. See [AddTraxAwsSecretsAsync](/docs/sdk-reference/configuration/add-trax-aws-secrets). | **`Trax.Effect.Configuration.Aws`** | `Trax.Effect`, and `AWSSDK.SecretsManager`, which it brings with it. |
| [Trax.Effect.Broadcaster.RabbitMQ](https://www.nuget.org/packages/Trax.Effect.Broadcaster.RabbitMQ) | `UseRabbitMq(connectionString)` on the `UseBroadcaster` builder, so lifecycle events raised in one process reach handlers in every other. See [Broadcaster Sinks](/docs/effect/broadcaster-sinks). | **`Trax.Effect.Broadcaster.RabbitMQ.Extensions`** | `Trax.Effect`. |
| [Trax.Effect.Broadcaster.SignalR](https://www.nuget.org/packages/Trax.Effect.Broadcaster.SignalR) | `UseSignalRHub()` on the `UseBroadcaster` builder and `MapTraxTrainEventHub()` for the endpoint, so browser and Blazor clients see train events as they happen. See [UseSignalRHub](/docs/sdk-reference/configuration/use-signalr-hub). | **`Trax.Effect.Broadcaster.SignalR.Extensions`** | `Trax.Effect`. |

## Trax.StateMachine

| Package | What it is for | Import | Pairs with |
|---|---|---|---|
| [Trax.StateMachine](https://www.nuget.org/packages/Trax.StateMachine) | The snapshot state-machine engine: state as language-neutral JSON that a C# backend and a TypeScript client agree on, authored through `IMachineBuilder`. Needs `Trax.Effect`; runs in process with no database. See [State Machines](/docs/statemachine). | `Trax.StateMachine` | Usually `Trax.StateMachine.Persistence`. |
| [Trax.StateMachine.Persistence](https://www.nuget.org/packages/Trax.StateMachine.Persistence) | `Machine<TState, TTrigger>`, the user-scoped snapshot store, the draft service, the run-once effect primitive, `AddStateMachines` and `AddTraxStateMachineSelfCheck`. See [AddStateMachines](/docs/sdk-reference/statemachine-api/add-state-machines). | `Trax.StateMachine.Persistence` | `Trax.Effect` and a data provider; `AddStateMachines` refuses to register without one. |
| [Trax.StateMachine.Client](https://www.nuget.org/packages/Trax.StateMachine.Client) | Drives a machine a host serves from .NET (Blazor, MAUI, Avalonia, WPF, another service): persisted ids from the client manifest, the change stream over a socket, each event predicted with the C# engine. See [.NET client](/docs/sdk-reference/statemachine-api/dotnet-client). | `Trax.StateMachine.Client` | `Trax.StateMachine` and `Trax.Client`, which it brings with it, and the host's client manifest. |
| [Trax.Client](https://www.nuget.org/packages/Trax.Client) | Sends a Trax host's GraphQL documents from .NET: queries and mutations over HTTP POST, subscriptions over one graphql-transport-ws socket, each by persisted id or as text. Every refusal or failure is a value. The typed documents `trax client --operations --lang csharp` generates are written against it. No dependencies. See [.NET client](/docs/sdk-reference/client-api/dotnet-client). | `Trax.Client` | The documents `trax client` generates, or a `TraxDocument` of your own. |
| [Trax.StateMachine.Testing](https://www.nuget.org/packages/Trax.StateMachine.Testing) | Replays the differential corpus produced by the TypeScript engine through the C# engine and returns the cases it fails to reproduce, proving the two engines agree, and checks that the machines an app commits are what its features derive (`CommittedMachines`). See [Codegen Pipeline](/docs/statemachine/codegen-pipeline). | `Trax.StateMachine.Testing` | A test project, and the corpus `trax machine generate` writes. |
| [Trax.StateMachine.Gherkin](https://www.nuget.org/packages/Trax.StateMachine.Gherkin) | Derives state machines from Gherkin features and their lexicon: each machine's IR, the host file that says who may use it, and the access report; runs the features on them in memory, lists what they leave out, and draws the event-storming board. `trax machine from-gherkin` is built on it. See [Feature machines](/docs/sdk-reference/statemachine-api/feature-machines). | `Trax.StateMachine.Gherkin` | Usually nothing: the CLI writes the files and `ServeFeatures` serves them. |
| [Trax.StateMachine.Gherkin.Reqnroll](https://www.nuget.org/packages/Trax.StateMachine.Gherkin.Reqnroll) | Reqnroll bindings that run the same features against a host in the test process, each person a user of their own. See [Feature bindings](/docs/sdk-reference/statemachine-api/feature-bindings). | `Trax.StateMachine.Gherkin.Reqnroll` | A Reqnroll test project. |

## Trax.Mediator

| Package | What it is for | Import | Pairs with |
|---|---|---|---|
| [Trax.Mediator](https://www.nuget.org/packages/Trax.Mediator) | `AddMediator(...)` on the `AddTrax` builder: discovers trains in the assemblies you name, dispatches by input type through `ITrainBus`, and refuses to start a host whose chains cannot run. See [Mediator](/docs/mediator). | **`Trax.Mediator.Extensions`** for `AddMediator`, `Trax.Mediator.Services.TrainBus` for `ITrainBus` | `Trax.Effect`, and a data provider to record the runs. |
| [Trax.Mediator.Testing](https://www.nuget.org/packages/Trax.Mediator.Testing) | `TrainTestHost`, which builds a train test's container in one statement, and the `EveryTrainHasInterface` guard, through `TrainGuards` and `TrainGuardFixture`. See [Architecture Guards](/docs/reference/architecture-guards). | `Trax.Mediator.Testing` | `Trax.Core.Testing`, in a test project. |

## Trax.Scheduler

| Package | What it is for | Import | Pairs with |
|---|---|---|---|
| [Trax.Scheduler](https://www.nuget.org/packages/Trax.Scheduler) | `AddScheduler(...)` on the `AddTrax` builder: cron and interval manifests, the work queue, retries, dead letters and dependent trains. Also `ITraxScheduler` for scheduling at run time, `AddTraxWorker`, `AddTraxJobRunner` with `UseTraxRunEndpoint` for remote runners, and `AddTraxSchedulerLiveness`. See [Scheduling](/docs/scheduler). | **`Trax.Scheduler.Extensions`** for the registration methods, `Trax.Scheduler.Services.Scheduling` for `Every`, `Cron` and `Schedule`, `Trax.Scheduler.Services.TraxScheduler` for `ITraxScheduler` | `Trax.Mediator` (brought with it) and a data provider. With Postgres or SQLite it runs jobs on local workers; with `UseInMemory()` it runs scheduled manifests inline and has no work-queue dispatcher, so a GraphQL `mode: QUEUE` request is refused with `TRAX_QUEUE_UNAVAILABLE` and nothing is written; use `mode: RUN` there. Use Postgres when several servers share the work. |
| [Trax.Scheduler.Lambda](https://www.nuget.org/packages/Trax.Scheduler.Lambda) | `UseLambdaWorkers()` and `UseLambdaRun()`: dispatch queued jobs and synchronous runs to an AWS Lambda function by direct invocation. See [UseLambdaWorkers](/docs/sdk-reference/scheduler-api/use-lambda-workers). | **`Trax.Scheduler.Lambda.Extensions`** | `Trax.Scheduler` in the scheduler host, and `Trax.Runner.Lambda` in the function. |
| [Trax.Scheduler.Sqs](https://www.nuget.org/packages/Trax.Scheduler.Sqs) | `UseSqsWorkers()`: dispatches queued jobs as SQS messages, plus the SQS-triggered Lambda consumer that runs them. See [UseSqsWorkers](/docs/sdk-reference/scheduler-api/use-sqs-workers). | **`Trax.Scheduler.Sqs.Extensions`**, `Trax.Scheduler.Sqs.Lambda` | `Trax.Scheduler`. |
| [Trax.Runner.Lambda](https://www.nuget.org/packages/Trax.Runner.Lambda) | `TraxLambdaFunction`, the base class for an AWS Lambda function that runs Trax trains. See [TraxLambdaFunction](/docs/sdk-reference/scheduler-api/trax-lambda-function). | `Trax.Runner.Lambda` | `Trax.Scheduler.Lambda` in the host that invokes it. |
| [Trax.Scheduler.Sandbox.Launcher](https://www.nuget.org/packages/Trax.Scheduler.Sandbox.Launcher) | `TraxSandboxLauncher`, the one process that starts sandboxes for `[TraxSandbox]` trains: gVisor under podman on one host; Jobs with a Kata RuntimeClass, a microVM per run, on a cluster, k3s on one machine included. Podman cannot run Kata. See [Sandbox launcher](/docs/sdk-reference/scheduler-api/trax-sandbox-launcher). | `Trax.Scheduler.Sandbox.Launcher`, `Trax.Scheduler.Sandbox.Launcher.Configuration` | Run as its own deployment; the hub uses `AddTraxSandbox` from `Trax.Scheduler`. |

## Trax.Api

| Package | What it is for | Import | Pairs with |
|---|---|---|---|
| [Trax.Api](https://www.nuget.org/packages/Trax.Api) | The services behind the GraphQL API: `AddTraxApi` (which `AddTraxGraphQL` calls for you) and `AddTraxHealthCheck`. See [API](/docs/api). | **`Trax.Api.Extensions`** | Comes with `Trax.Api.GraphQL`. |
| [Trax.Api.GraphQL](https://www.nuget.org/packages/Trax.Api.GraphQL) | `AddTraxGraphQL(...)` and `UseTraxGraphQL()`: a HotChocolate schema with queries, mutations and subscriptions generated from your trains. See [API](/docs/api) and [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql). | **`Trax.Api.GraphQL.Extensions`** | A data provider and an auth package below. It brings `Trax.Api`, `Trax.Mediator` and `Trax.Scheduler` with it. |
| [Trax.Api.Dashboard](https://www.nuget.org/packages/Trax.Api.Dashboard) | `UseTraxApiDashboard(...)`: serves the operations dashboard, a React app built into the package, at `/trax/dashboard`, behind the authorization posture you choose. It reads and changes everything through the Trax GraphQL endpoint. See [API Dashboard](/docs/sdk-reference/api-dashboard). | **`Trax.Api.Dashboard.Extensions`** | `Trax.Api.GraphQL`, mapped with `UseTraxGraphQL()`. |
| [Trax.Api.Console.Terminal](https://www.nuget.org/packages/Trax.Api.Console.Terminal) | `trax-console`, a dotnet tool: the operations console in a terminal, and the same lists, actions and streams as JSON lines for scripts and agents. It sends only the console's documents. See [trax-console](/docs/reference/trax-console). | (a tool) | A host that serves the console, or calls `UseTraxOperatorConsoleDocuments()`, and an API key or JWT its operations gate accepts. |
| [Trax.Api.GraphQL.Audit](https://www.nuget.org/packages/Trax.Api.GraphQL.Audit) | `AddAudit<TSink>()` on the GraphQL builder: an audit entry for each operation, written to your sink. See [AddAudit](/docs/sdk-reference/api-audit/add-audit). | **`Trax.Api.GraphQL.Audit`** | `Trax.Api.GraphQL`. |
| [Trax.Api.GraphQL.PersistedOperations](https://www.nuget.org/packages/Trax.Api.GraphQL.PersistedOperations) | `UsePersistedOperations(...)` on the GraphQL builder and `AddPersistedOperationStore`: an allow-list of operations that callers run by id. See [Persisted Operations](/docs/api/persisted-operations). | **`Trax.Api.GraphQL.PersistedOperations.Extensions`** | `Trax.Api.GraphQL`. |
| [Trax.Api.GraphQL.Testing](https://www.nuget.org/packages/Trax.Api.GraphQL.Testing) | Tests against a host through `TraxHub` and `TraxHubTests`, whose callers sign in with the app's own issuer, its subscriptions through `TraxHubSocket`, a train test's caller, and cross-schema GraphQL guards through `CrossSchemaGuards` and `CrossSchemaGuardFixture`. See [Architecture Guards](/docs/reference/architecture-guards). | `Trax.Api.GraphQL.Testing` | `Trax.Core.Testing`, in a test project. |
| [Trax.Api.Auth](https://www.nuget.org/packages/Trax.Api.Auth) | The principal model the auth packages share: `TraxPrincipal`, `ITraxPrincipalResolver`, `AddTraxPrincipalAccessor`. See [TraxPrincipal](/docs/sdk-reference/api-auth/trax-principal). | **`Trax.Api.Auth`** | Comes with each auth package below. |
| [Trax.Api.Auth.ApiKey](https://www.nuget.org/packages/Trax.Api.Auth.ApiKey) | `AddTraxApiKeyAuth(...)`: API-key authentication. See [AddTraxApiKeyAuth](/docs/sdk-reference/api-auth/add-trax-api-key-auth). | **`Trax.Api.Auth.ApiKey`** | `Trax.Api.GraphQL`. |
| [Trax.Api.Auth.Jwt](https://www.nuget.org/packages/Trax.Api.Auth.Jwt) | `AddTraxJwtAuth(...)`, the `AddTraxCognitoJwtAuth`, `AddTraxEntraJwtAuth` and `AddTraxGoogleJwtAuth` presets, and `AddTraxJwtDispatcher` for several issuers on one endpoint. See [AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth). | **`Trax.Api.Auth.Jwt`** | `Trax.Api.GraphQL`. |
| [Trax.Api.Auth.Jwt.Cognito](https://www.nuget.org/packages/Trax.Api.Auth.Jwt.Cognito) | `UseCognito(region, userPoolId, clientId)` on the JWT builder, which also checks Cognito's `token_use` claim. See [UseCognito](/docs/sdk-reference/api-auth/use-cognito). | **`Trax.Api.Auth.Jwt.Cognito`** | `Trax.Api.Auth.Jwt`. |
| [Trax.Api.Auth.Oidc](https://www.nuget.org/packages/Trax.Api.Auth.Oidc) | `AddTraxOidcAuth(...)`: the browser-facing OpenID Connect code flow, with a session cookie. See [AddTraxOidcAuth](/docs/sdk-reference/api-auth/add-trax-oidc-auth). | **`Trax.Api.Auth.Oidc`** | A host that browsers sign in to. Token-based API clients use `Trax.Api.Auth.Jwt` instead. |
| [Trax.Api.Auth.Tailscale](https://www.nuget.org/packages/Trax.Api.Auth.Tailscale) | `AddTraxTailscaleAuth(...)`: sign-in by tailnet identity, from the headers Tailscale serve adds, trusted only from the proxy `trax deploy` puts in front of the hub. See [AddTraxTailscaleAuth](/docs/sdk-reference/api-auth/add-trax-tailscale-auth). | **`Trax.Api.Auth.Tailscale`** | A hub deployed with `"exposure": "tailnet"`. It refuses to start anywhere else. |
| [Trax.Api.Auth.Jwt.Testing](https://www.nuget.org/packages/Trax.Api.Auth.Jwt.Testing) | `TestJwksServer` and `TestTokenIssuer`: a local JWKS endpoint and signed tokens for integration tests, and `CreateCognitoIssuer()` on the server for Cognito-shaped ones. See [JWT Testing](/docs/sdk-reference/api-auth/test-jwks-server). | `Trax.Api.Auth.Jwt.Testing` | `Trax.Api.Auth.Jwt`, in a test project. It brings `Trax.Api.Auth.Jwt.Cognito.Issuer` with it. |
| [Trax.Api.Auth.Jwt.Cognito.Issuer](https://www.nuget.org/packages/Trax.Api.Auth.Jwt.Cognito.Issuer) | `CognitoTokenIssuer` and `IRefreshTokenStore`: tokens shaped like Cognito's, for a local Cognito stand-in or for testing `UseCognito`. See [Cognito Issuer](/docs/sdk-reference/api-auth/cognito-token-issuer). | `Trax.Api.Auth.Jwt.Cognito.Issuer` | `Trax.Api.Auth.Jwt.Cognito`. In a test project, `Trax.Api.Auth.Jwt.Testing`, for `CreateCognitoIssuer()`. |

`Trax.Core.Analyzers`, the Roslyn analyzer for CHAIN001 and CHAIN002, is no longer built. Its last
release reports nothing and the host checks every chain at startup instead; remove a reference to
it. See [Trax.Core.Analyzers](/docs/core/analyzer).

## Analyzers

| Package | What it is for | Import | Pairs with |
|---|---|---|---|
| [Trax.Analyzers](https://www.nuget.org/packages/Trax.Analyzers) | Opt-in Roslyn rules, every one an error: culture and comparer bugs, async and cancellation mistakes, regex timeouts, the null-forgiving operator, and bans on reading the clock, chance or the console. A development dependency; it adds no runtime reference. See [Trax.Analyzers](/docs/reference/analyzers). | None; reference it with `PrivateAssets="all"` | Any project, Trax or not. |
| [Trax.Analyzers.Annotations](https://www.nuget.org/packages/Trax.Analyzers.Annotations) | Attributes that tune the rules from your own code: a parameter whose arguments must be named, a culture-insensitive type, a call to leave out of the blocking-call or cancellation-token checks. They are conditional and leave no reference in the compiled assembly. | `Trax.Analyzers.Annotations` | `Trax.Analyzers`. |

## Tools and templates

| Package | What it is for | Install | Pairs with |
|---|---|---|---|
| [Trax.Cli](https://www.nuget.org/packages/Trax.Cli) | The `trax` dotnet tool: `trax generate` scaffolds a project from a GraphQL SDL or OpenAPI schema, `trax machine` scaffolds a state machine, generates its TypeScript twin and derives machines from features, `trax lexicon` formats lexicons, `trax client` generates a frontend's typed client, and `trax deploy` deploys the hosts to compose, AWS or Kubernetes. See [CLI](/docs/reference/cli). | `dotnet tool install --global Trax.Cli` | Nothing; it is a tool, not a library. |
| [Trax.Samples.Templates](https://www.nuget.org/packages/Trax.Samples.Templates) | `dotnet new` templates: `trax-api`, `trax-scheduler` and `trax-hub`, each a runnable host with a README and an NUnit test project. See [Templates](/docs/reference/templates). | `dotnet new install Trax.Samples.Templates` | Nothing; the generated projects reference the packages they need. |

## SDK Reference

> [AddTrax / AddEffects](/docs/sdk-reference/configuration) | [UsePostgres](/docs/sdk-reference/configuration/use-postgres) | [AddMediator](/docs/sdk-reference/configuration/add-mediator) | [AddScheduler](/docs/sdk-reference/scheduler-api/add-scheduler) | [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql) | [UseTraxApiDashboard](/docs/sdk-reference/api-dashboard/use-trax-api-dashboard)
