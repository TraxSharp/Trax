---
title: TrainAuthorizationGrant
description: "Reference for TrainAuthorizationGrant, the trains a caller may run, captured in a request and applied to background triggers and dead-letter requeues."
type: reference
area: scheduling
parent: Scheduler API
grand_parent: SDK Reference
nav_order: 25
package: Trax.Scheduler
namespace: Trax.Scheduler.Services.Operations
source:
  - Trax.Scheduler/src/Trax.Scheduler/Services/Operations/TrainAuthorizationGrant.cs
---

# TrainAuthorizationGrant

The trains a caller may run, decided while the caller's request is in hand, for work that outlives the request. A manifest trigger and a dead-letter requeue authorize the caller for the manifest's train as `ITrainExecutionService.QueueAsync` would ([Authorization: The Operations Surface](/docs/security/authorization-rules#the-operations-surface)). Background work, such as [`IDeadLetterRequeueJobs`](/docs/sdk-reference/scheduler-api/i-dead-letter-requeue-jobs) or a [bulk operation](/docs/sdk-reference/graphql-api/mutations/bulk-operations), has no request to authorize against, so it captures a grant when it starts and applies it while it runs. Inside `Apply()`, the grant decides instead of the train authorization service.

## Signature

```csharp fragment
namespace Trax.Scheduler.Services.Operations;

public sealed class TrainAuthorizationGrant
{
    public static Task<TrainAuthorizationGrant> CaptureAsync(IServiceProvider services, CancellationToken ct = default);
    public bool Permits(string trainName);
    public IDisposable Apply();
}
```

## Members

| Member | Description |
|--------|-------------|
| [`CaptureAsync`](#captureasync) | Authorizes the current caller for every registered train and keeps those it passes |
| [`Permits`](#permits) | Whether the grant lets its caller run the train with this interface `FullName` |
| [`Apply`](#apply) | Applies the grant to the current async flow until the handle is disposed |

## CaptureAsync

Runs the same check a trigger runs for each train the host's `ITrainDiscoveryService` registers: the registered `ITrainAuthorizationService` when there is one, otherwise a trusted scope passes, otherwise a train with `[TraxAuthorize]` is refused unless the host called `AllowMissingAuthorizationService()`. The trains that pass are kept, by interface `FullName`. Call it on the caller's own flow, inside the request, with services from the request's scope. Called from the background work itself it sees no caller and grants only what a caller with no identity may run.

## Permits

`true` when the train with this interface `FullName` passed when the grant was captured. A train registered after the capture, or one that failed, is not permitted.

## Apply

Sets the grant as the current one on this async flow, and on flows started from it, until the returned handle is disposed; disposing restores the grant that was current before. While it is applied, a manifest trigger or dead-letter requeue on the flow is decided by `Permits` alone, and one for a train the host does not register is refused, even inside a trusted scope. Open it on the background flow the work runs on, in a `using`.

## Example

```csharp compile
using Trax.Scheduler.Services.Operations;
using Trax.Scheduler.Services.TraxScheduler;

public class RequeueLater(IServiceProvider requestServices, ITraxScheduler scheduler)
{
    public async Task StartAsync(long deadLetterId, CancellationToken ct)
    {
        // On the request's flow: decide now which trains this caller may run.
        var grant = await TrainAuthorizationGrant.CaptureAsync(requestServices, ct);

        _ = Task.Run(async () =>
        {
            // On the background flow: the grant decides.
            using var applied = grant.Apply();
            await scheduler.RequeueDeadLetterAsync(deadLetterId, CancellationToken.None);
        });
    }
}
```

## See also

- [IOperationsService: Authorization](/docs/sdk-reference/scheduler-api/i-operations-service#authorization)
- [Where authorization is checked](/docs/security/where-authorization-is-checked)
- [Central ADR 0017](https://github.com/TraxSharp/Trax/blob/main/Trax.Docs/adr/0017-a-callers-enqueue-goes-through-the-mediator.md)
