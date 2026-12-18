---
title: AddTraxHealthChecks
description: Reference for AddTraxHealthChecks and MapTraxHealthChecks, the liveness and readiness endpoints a Trax hub or worker serves, anonymous and status-only.
type: reference
area: scheduling
parent: Scheduler API
grand_parent: SDK Reference
nav_order: 26
package: Trax.Scheduler
namespace: Trax.Scheduler.Extensions
source:
  - Trax.Scheduler/src/Trax.Scheduler/Extensions/TraxHealthChecksExtensions.cs
  - Trax.Scheduler/src/Trax.Scheduler/Services/SchedulerLiveness/ProcessUpHealthCheck.cs
---

# AddTraxHealthChecks

`AddTraxHealthChecks()` registers ASP.NET Core health checks with Trax's liveness check, and `MapTraxHealthChecks()` serves liveness and readiness to an orchestrator. Both are on `TraxHealthChecksExtensions` and work the same on a hub and on a worker.

## Signature

```csharp fragment
public static class TraxHealthChecksExtensions
{
    public const string LiveTag = "live";
    public const string ReadyTag = "ready";
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    public static IHealthChecksBuilder AddTraxHealthChecks(this IServiceCollection services);
    public static IEndpointRouteBuilder MapTraxHealthChecks(this IEndpointRouteBuilder endpoints);
}
```

## Returns

`AddTraxHealthChecks` returns the `IHealthChecksBuilder`, to add readiness checks tagged `ready`. `MapTraxHealthChecks` returns the endpoint route builder.

## Behavior

- `AddTraxHealthChecks` adds one check, `trax-live`, tagged `live`. In a process whose scheduler runs a JobDispatcher it is [AddTraxSchedulerLiveness](/docs/sdk-reference/scheduler-api/add-trax-scheduler-liveness): unhealthy when the dispatcher stops completing polling cycles. In a process with no dispatcher, such as a worker started with `AddTraxWorker`, it reports healthy whenever the process answers. Which one applies is decided each time the check runs, from the finished container, so registering the scheduler after this call changes nothing.
- It adds no readiness check. A hub adds [AddTraxHealthCheck](/docs/sdk-reference/graphql-api/add-trax-health-check) with the `ready` tag; a path with no checks tagged for it answers `Healthy`.
- Calling `AddTraxHealthChecks` twice registers `trax-live` twice, which ASP.NET Core refuses when the checks run.
- `MapTraxHealthChecks` maps `/health/live` to the checks tagged `live` and `/health/ready` to those tagged `ready`, both anonymous. Each answers with the status alone, `Healthy`, `Degraded` or `Unhealthy` as `text/plain`, and never a check's description or data, so an anonymous caller learns nothing about queue depth, failures or the database. ASP.NET Core answers `Unhealthy` with HTTP 503 and the other two with 200.

## Examples

A hub, with the run counts as readiness:

```csharp compile
using Trax.Api.Extensions;

builder.Services.AddTraxHealthChecks().AddTraxHealthCheck(tags: "ready");

var hub = builder.Build();
hub.MapTraxHealthChecks();
```

A worker:

```csharp compile
builder.Services.AddTraxHealthChecks();

var worker = builder.Build();
worker.MapTraxHealthChecks();
```

## See also

- [AddTraxSchedulerLiveness](/docs/sdk-reference/scheduler-api/add-trax-scheduler-liveness)
- [Scheduler Health & Liveness](/docs/scheduler/health-and-liveness)
