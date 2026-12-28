---
authors: [Theauxm]
repos: [mediator, scheduler, api, dashboard]
areas: [platform, graphql]
status: accepted
---

# A caller's enqueue goes through the mediator

Anything that enqueues a train with a train and input a caller chose goes through
`ITrainExecutionService.QueueAsync`, which applies the train's `[TraxAuthorize]` requirements,
its `OnQueue` hook and its subject key. Only system-initiated enqueues (the ManifestManager, and
dormant dependents a parent train activates) and admin-surface actions on manifests (trigger,
dead-letter requeue) may build a work queue row themselves. The admin actions still pass the
admin surface's gate, and on top of it the caller is authorized for the manifest's train as
`QueueAsync` would authorize it: a single trigger or requeue the caller may not run is refused,
and a batch skips it with a note. A cron or interval run, a dormant dependent, and host code in a
trusted scope are not checked.

The operations console is a client of the API's operations namespace. Its queue, re-queue and run
actions are `queueTrain`, `requeueExecution` and `runTrain`, which go through `QueueAsync` (or the
mediator's run) under the caller's own principal, so the train's `[TraxAuthorize]` requirements
apply to it as to any caller. No code opens a trusted scope for it.

## Status

**Accepted.**

## Considered options

**Authorizing each surface where it enqueues.** What the code did: the operations service,
the queue dialog and the re-queue button each wrote their own row, and only some of them
checked anything. Every new surface was a new chance to forget, and three of them had. Routing
through one method makes the check impossible to skip by writing a new caller.

**Leaving manifest triggers and dead-letter requeues to the admin gate alone.** What this
recorded until 2026-12-04. Those paths let the caller choose which manifest, never the train or
the input, so the gate was taken to be enough. It was not: a support role past `GateOperations`
could start a run of a train whose `[TraxAuthorize]` it does not satisfy by triggering that
train's manifest, which `queueTrain` would refuse it. A gate is one role for the whole surface;
the train's requirements are the only statement of who may run it.

**Exempting the dashboard from per-train requirements.** What this recorded until 2026-10-23: a
Blazor Server circuit has no HTTP request behind a click, so the enforcer could not read the user,
and the dashboard enqueued inside a trusted scope instead. The Blazor dashboard is gone; the
console that replaced it sends each action as a GraphQL request, so the exemption has nothing left
to cover.

**Checking authorization inside `TraxScheduler`, with no way out for host code.** Rejected
because `TraxScheduler` is also called from a host's own background code, where there is no user;
a check there would refuse every such call for a train with requirements. The check that is there
honours a trusted scope, as `QueueAsync` does, and a requeue-all or bulk operation, which outlives
its request, runs under a `TrainAuthorizationGrant` captured from the caller when it starts.

## Consequences

The operations service authorizes before it reads the caller's input, so a caller who may not
run a train learns nothing about the input it expects from a parse error. `OperationsService`
takes `ITrainExecutionService` as a required dependency, so an API-only host needs
`AddMediator` as well. The mediator's runtime fail-closed check for a `[TraxAuthorize]` train with no
enforcer registered honours a trusted scope the same way the enforcer does. That exemption only
matters where hosted services do not run (the Lambda runner, a bare `ServiceProvider`): in a
hosted app, `AuthorizationRegistrationValidator` refuses to start a host with `[TraxAuthorize]`
trains and no `ITrainAuthorizationService` unless it calls `AllowMissingAuthorizationService()`
(mediator/0001), so a scheduler-only host needs that opt-out or an enforcer.

A trigger or dead-letter requeue for a train this host does not register is refused outside a
trusted scope, since the check cannot be made. A host that calls `ITraxScheduler.TriggerAsync` or
`RequeueDeadLetterAsync` from its own background code for a `[TraxAuthorize]` train must open a
trusted scope, the same rule as for `QueueAsync`. A `TraxScheduler` resolved as its concrete type
rather than through `ITraxScheduler` has no caller to ask, so it asks the host's
`ITrainAuthorizationService` about every train as an unknown caller: no trusted scope and no
`AllowMissingAuthorizationService()` opt-out applies. A `TraxScheduler` built by hand, or resolved
on a host with no authorization service, has nothing to ask. Under a captured grant the grant
decides every train, and a train the scheduler cannot find (one it does not register, or any train
when it was built without the discovery service) is refused. Outside a grant it refuses a
`[TraxAuthorize]` train and does not check the others.

A dormant dependent's input is chosen at runtime by the parent train's code
(`IDormantDependentContext.ActivateAsync(externalId, input)`), not fixed by a manifest, and its
entry skips `QueueSubjectKey` and `OnQueue`. It is system-initiated work running inside a train
that was itself authorized or scheduled, which is why it may build its own row.

## Exemplars

**Enforced elsewhere:** `WorkQueueCreationSitesTests` in the `Tests.Meta` projects of
Trax.Scheduler (allow-list: the ManifestManager's scheduled enqueue, dormant dependents, and
`TraxScheduler`'s manifest trigger and dead-letter requeue), and Trax.Api (no allowed
sites). `OperationsServiceAuthorizationTests` in Trax.Scheduler pins the refusal itself, running the
operations service against the real mediator. `ManifestTriggerAuthorizationTests` in Trax.Scheduler
pins the trigger and dead-letter requeue checks, the batch skips, the trusted scope and the grant,
and the same checks on a scheduler with no caller to ask;
`OperationsTrainAuthorizeE2ETests` in Trax.Api pins them on a JWT host behind `GateOperations`. `QueueTrainAuthorizationTests` in Trax.Api pins
only the error shape, the `TRAX_AUTHORIZATION` error `queueTrain` returns.

Not covered: the guards find `WorkQueue.Create` by text, so a call through a helper outside `src` would pass.
`WorkQueue`'s parameterless constructor is protected, so there is no other way to build a row. Nothing checks that the manifest paths stay behind the admin
gate; that posture is api/0004's. The trigger check finds the train by the manifest's name, so a
manifest whose name no registration matches is refused rather than checked.

## Changelog

- **2026-12-08**: The Trax.Dashboard guard is gone with its folder; the exemplars no longer name it.
- **2026-12-08**: A `TraxScheduler` with no caller to ask (built by hand, or resolved as its
  concrete type) refuses a `[TraxAuthorize]` train unless a captured grant permits it, and under a
  grant refuses a train it cannot find.
- **2026-12-04**: Manifest triggers (single, batch, group) and dead-letter requeues (single,
  batch, requeue-all, bulk) now authorize the caller for the manifest's train on top of the admin
  gate. A support role past `GateOperations` could otherwise run a train it may not queue. Host
  code needs a trusted scope for a `[TraxAuthorize]` train; background jobs carry a
  `TrainAuthorizationGrant`.

- **2026-10-23**: The dashboard's trusted scope is no longer described: the Blazor dashboard that
  opened it is gone, and the operations console's actions go through the API's operations under the
  caller's own per-train authorization.
- **2026-10-23**: The admin surface's posture no longer includes `RequireAuthorization` (api/0004).
- **2026-10-01**: The dashboard's Run dialog calls `IOperationsService.RunTrainAsync` inside the
  trusted scope instead of submitting to the job submitter itself.
- **2026-09-24**: `WorkQueue.Create` is now the only way to build a row, so the guards' text
  match no longer misses an object initializer.
- **2026-09-23**: Recorded that the dashboard's trusted scope flows into the `OnQueue` hook and
  `QueueSubjectKey`, so trains they run or enqueue, including from `Task.Run`, skip their own
  `[TraxAuthorize]`.
- **2026-09-23**: Recorded.
