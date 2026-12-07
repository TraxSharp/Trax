---
title: DeployManifest
description: Reference for --trax-export-deploy and the DeployManifest a host writes with it, which trax deploy reads to build the host's infrastructure.
type: reference
area: data
parent: Configuration
grand_parent: SDK Reference
nav_order: 17
package: Trax.Effect
namespace: Trax.Effect.Configuration.Deploy
source:
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/DeployManifest.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/DeployDatabase.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/DeployEndpoints.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/DeployAuthenticationScheme.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/TraxDeployExport.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/DeployFact.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/IDeployManifestSource.cs
  - Trax.Effect/src/Trax.Effect/Configuration/Deploy/DeployExportServeGate.cs
---

# DeployManifest

What a host needs from where it is deployed, as it reports it when started with `--trax-export-deploy <path>`: its
roles, its database, the transports it connects to, the endpoints a load balancer routes to, and the authentication
schemes it registers. `trax deploy` reads it, so the infrastructure it builds follows the host's code.

## Signatures

```csharp fragment
public static class TraxDeployExport
{
    public const string Argument = "--trax-export-deploy";
    public static string? Path { get; }
    public static bool Requested { get; }
    public static string? PathIn(IReadOnlyList<string> args);
}

public sealed class DeployManifest
{
    public const int CurrentVersion = 2;
    public const string SecretSourcesSection = "Trax:Deploy:SecretSources";
    public int Version { get; set; }
    public IList<string> Roles { get; set; }
    public DeployDatabase? Database { get; set; }
    public IList<string> Transports { get; set; }
    public DeployEndpoints Endpoints { get; set; }
    public IList<DeployAuthenticationScheme> Authentication { get; set; }
    public IList<string> SecretSources { get; set; }
    public string Write();
    public static DeployManifest Read(string json);
}
```

```csharp fragment
public sealed class DeployEndpoints
{
    public string? GraphQL { get; set; }
    public IDictionary<string, string>? Contracts { get; set; }
    public string? Health { get; set; }
    public string? Console { get; set; }
}
```

## Properties

| Property | What it holds |
|---|---|
| `Version` | The format version, `2`. Version 2 added `Endpoints.Contracts`, so a `trax` that reads up to version 1 refuses the manifest of a host built with these packages and says to update the tool, rather than deploy a host without routing to its contract schemas. `Read` refuses a newer one. |
| `Roles` | Sorted: `api` when the host maps the Trax GraphQL endpoint or a contract schema with `UseTraxGraphQL`, `job-runner` when it maps a runner endpoint with `UseTraxJobRunner` or `UseTraxRunEndpoint`, `scheduler` for `AddScheduler`, `worker` for `AddTraxWorker`. |
| `Database` | `DeployDatabase`: `Provider` is `postgres`, `sqlite` or `in-memory`; `MigratesOnStart` is false when the code calls `SkipMigrations()`. Null with no data provider. |
| `Transports` | Sorted: `rabbitmq` when the host broadcasts through RabbitMQ (`UseRabbitMq`) or its persisted operations invalidate their caches through it (`UseRabbitMqInvalidation`). |
| `Endpoints` | `DeployEndpoints`: the paths of `GraphQL` (`UseTraxGraphQL`), `Health` (`MapHealthChecks`) and `Console` (`UseTraxApiDashboard`), each null when not mapped, and `Contracts`, each [contract schema](/docs/sdk-reference/graphql-api/add-contract-schema)'s name with the path `UseTraxGraphQL` mapped it at, null when the host serves none. A host that serves only contract schemas has a null `GraphQL` and its contracts in `Contracts`; `trax deploy` treats a host with either as serving HTTP. |
| `Authentication` | `DeployAuthenticationScheme` per registered scheme, sorted by `Name`, with its `Handler` type name (`JwtBearerHandler`, `OpenIdConnectHandler`, ...). |
| `SecretSources` | Sorted: where the host reads secrets from at start besides its environment. `aws-secrets` when it calls [AddTraxAwsSecretsAsync](/docs/sdk-reference/configuration/add-trax-aws-secrets). A reader marks itself with `Trax:Deploy:SecretSources:<name> = true` in the host's configuration (`SecretSourcesSection`). A Kubernetes environment on EKS refuses a host without `aws-secrets`, since that is the only way its secrets reach it. |

## Behavior

`RunTraxAsync`, on a `WebApplication` or any `IHost`, writes the manifest and returns without starting the host when
the process was started with `--trax-export-deploy <path>`. It first runs every startup check the host registers, the
same ones the client export runs, so a host that would refuse to start (demo credentials outside Development, an
operations namespace with no gate) refuses the export too and writes nothing. `UsePostgres` and `UseSqlite` open no
database in an exporting process, and one that calls `app.Run()` instead of `RunTraxAsync` refuses to start.

`TraxDeployExport.Path` is the path after the argument on this process's command line, `Requested` whether there is
one, and `PathIn(args)` the same for any arguments. The argument without a path throws `ArgumentException`.

## Example

```bash
dotnet Orders.dll --trax-export-deploy deploy.json
```

```json
{
  "version": 2,
  "roles": ["api", "scheduler"],
  "database": { "provider": "postgres", "migratesOnStart": true },
  "transports": [],
  "endpoints": {
    "graphQL": "/trax/graphql",
    "contracts": { "tracker": "/tracker/graphql" },
    "health": "/trax/health"
  },
  "authentication": [{ "name": "Bearer", "handler": "JwtBearerHandler" }],
  "secretSources": []
}
```

## See also

- [TraxMigrate](/docs/sdk-reference/configuration/trax-migrate), the deployment step that migrates
- [Client manifest](/docs/sdk-reference/statemachine-api/client-manifest), the other export a host writes
