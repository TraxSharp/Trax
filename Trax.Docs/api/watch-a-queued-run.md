---
title: Watch a queued run
description: "Follow a train queued with mode QUEUE from a GraphQL client: runProgress for the caller who queued it, onTrainStateChanged for a stream of every run."
type: how-to
area: api
nav_order: 20
---

# Watch a queued run

A [`[TraxMutation]`](/docs/sdk-reference/graphql-api/trax-graphql-attribute) mutation called with
`mode: QUEUE` returns an `externalId` and a `workQueueId`, but no `metadataId`: the run does not
exist yet. The run the scheduler later dispatches carries the same `externalId` (see
[Queued runs](/docs/sdk-reference/graphql-api/mutations/dispatch#queued-runs)), and a client follows it
by that id.

There are two ways to follow it, and they expose different things:

| You want | Use | Who sees the run |
|---|---|---|
| The caller who queued the run follows it | [`[TraxRunProgress]`](/docs/sdk-reference/graphql-api/run-progress) and `runProgress(runId)` | The caller who queued it, nobody else |
| A stream of every run of the train, for whoever the train admits | [`[TraxBroadcast]`](/docs/sdk-reference/graphql-api/trax-broadcast-attribute) and `onTrainStateChanged` | Every subscriber the train's posture admits, whoever started the run |

Start with `runProgress`. `[TraxBroadcast]` sends every caller's runs to every subscriber it admits, which is
what an operator's live view wants and rarely what a customer's page should get.

## Follow your own run

1. Put `[TraxRunProgress]` on the train. The attribute is in Trax.Effect, so the train needs no reference to the API.

   ```csharp compile
   using Trax.Core.Functional;
   using Trax.Effect.Attributes;
   using Trax.Effect.Services.EffectJunction;
   using Trax.Effect.Services.ServiceTrain;

   [TraxMutation(GraphQLOperation.Queue)]
   [TraxAuthorize]
   [TraxRunProgress]
   public class ImportOrdersTrain : ServiceTrain<ImportOrdersInput, ImportOrdersOutput>, IImportOrdersTrain
   {
       protected override Task<Either<Exception, ImportOrdersOutput>> Junctions() =>
           Chain<SaveOrders>().Resolve();
   }

   public interface IImportOrdersTrain : IServiceTrain<ImportOrdersInput, ImportOrdersOutput>;

   public record ImportOrdersInput(string Source);

   public record ImportOrdersOutput(int Imported);

   public class SaveOrders : EffectJunction<ImportOrdersInput, ImportOrdersOutput>
   {
       public override Task<ImportOrdersOutput> Run(ImportOrdersInput input) =>
           Task.FromResult(new ImportOrdersOutput(0));
   }
   ```

2. Send the mutation with `mode: QUEUE` and keep its `externalId`. That is the `runId`.
3. Follow it. From a client [`trax client`](/docs/reference/cli#frontend-clients-trax-client) generated, `useRunProgress(runId)` does
   the rest: it reads the run once, subscribes to what follows, reads again after a lost event, and follows a
   failed manifest run into its retry. From any other client, read it with `query { runProgress(runId) }` and
   follow it with `subscription { runProgress(runId) }`:

   ```graphql
   subscription Follow($runId: String!) {
     runProgress(runId: $runId) {
       sequence
       state
       step { position name state }
       failure
       problem { code message }
     }
   }
   ```

The first event is the state the run is in when the subscription starts, `QUEUED` until the scheduler dispatches
it, so there is no race to subscribe before queueing, and a run that already ended still says how. The stream
completes after the run's last state. A step appears only when the host calls
[`AddJunctionEvents()`](/docs/sdk-reference/configuration/add-junction-events).

Another caller, an operator and an anonymous one all get `NOT_FOUND` for the same id.
[Run progress](/docs/sdk-reference/graphql-api/run-progress) has the fields, the limits and the problem codes.

On a host whose trains run in a worker, the worker's steps and states reach the hub's subscription only when both
processes register the same [broadcaster](/docs/effect/broadcaster-sinks).

## Watch every run of a train

For an operator-wide stream, put `[TraxBroadcast]` on the train and subscribe to `onTrainStateChanged`. Every run of
the train is published to every subscriber the train's posture admits, whoever started it, and `output` is withheld
from them unless the host opts the train in. The steps below follow one queued run that way, for a client that
watches the stream anyway.

### Subscribe first, then queue

1. Open the socket and subscribe to `onTrainStateChanged` **before** sending the mutation. There is no replay, and a short train can finish before a subscription opened afterwards is registered.
2. Send the mutation over HTTP and keep its `externalId`. Buffer any events that arrive before the response does.
3. Keep only events whose `externalId` matches. The subscription was opened before the `externalId` existed, so it cannot carry the filter, and the client filters.
4. Stop at the first terminal state: `COMPLETED` (read `output`), `FAILED` (read `failureReason`) or `CANCELLED`.

```graphql
subscription {
  onTrainStateChanged {
    externalId
    metadataId
    trainState
    sequence
    output
    failureReason
  }
}
```

```text
mutation  -> { "externalId": "66b533589bf747f1aac661a5deeea356", "workQueueId": 2 }
event     -> { "externalId": "66b5...a356", "metadataId": 55, "trainState": "IN_PROGRESS", "sequence": 1 }
event     -> { "externalId": "66b5...a356", "metadataId": 55, "trainState": "COMPLETED", "sequence": 2, "output": { ... } }
```

### Subscribe after queueing

When the client cannot open the subscription first, it can subscribe after the mutation returns with the `externalId` as the filter, and receive only that run's events:

```graphql
subscription Follow($externalId: String) {
  onTrainStateChanged(externalId: $externalId) {
    metadataId
    trainState
    sequence
    output
    failureReason
  }
}
```

A run that starts before that subscription is registered sends its earlier events to nobody, and a short run can finish in that window. Give the wait a timeout, and read the outcome another way when it expires: `operations.executions(externalId:)` for an operator, the app's own data otherwise.

### Check what the subscriber needs

What the subscriber needs and what it should expect:

- The train carries `[TraxBroadcast]` and a posture that admits the caller (for example the same `[TraxAuthorize(Roles = ...)]` that lets it call the mutation), unless the caller satisfies the operations authorization. Without it the subscription is refused with `TRAX_AUTHORIZATION`, as [Who receives what](/docs/sdk-reference/graphql-api/subscriptions#who-receives-what) says, even on a host that exposes operations.
- A failed delivery that the dispatcher requeues (`MaxDispatchAttempts`) creates a new execution row with the same `externalId` and emits no event; the client sees events only from the attempt a runner started. A run that fails at dispatch for good, its deliveries exhausted or its stored input unreadable, emits `onTrainFailed` and a `FAILED` `onTrainStateChanged` with its `externalId` and no `IN_PROGRESS` before it, as a train's own failure does. Its `failureException` is `DispatchFailed` and its `failureReason` a fixed sentence pointing at the run's record, so a broadcast subscriber sees the masked reason; the cause is on the execution row, which the operations queries return. Still give the wait a timeout: a lost event, or a host that stops mid-dispatch, leaves the run to the stale-pending reaper, whose failure (`failureException` `StalePendingTimeout`) is emitted the same way but only after its timeout.
- A `sequence` that skips a number means events were lost. An operator can look the run up in `operations.executions`; a client without that access should read the outcome from the app's own data (a [query model](/docs/sdk-reference/graphql-api/query-models) over what the train wrote).
- A queued run that fails is not retried.

A runnable C# version of this loop over `System.Net.WebSockets` is the `GraphQLWebSocketClient` in `tests/Trax.Samples.ChatService.E2E/Utilities` of [Trax.Samples](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples); see [Testing subscriptions](/docs/cross-cutting/e2e-testing#testing-subscriptions).

## SDK Reference

> [TraxRunProgress](/docs/sdk-reference/graphql-api/run-progress) | [Subscriptions](/docs/sdk-reference/graphql-api/subscriptions) | [dispatch mutations](/docs/sdk-reference/graphql-api/mutations/dispatch) | [TraxBroadcast](/docs/sdk-reference/graphql-api/trax-broadcast-attribute)
