---
name: trax-broadcast-events
description: Use when a Trax app runs trains in more than one process (a hub and workers, replicas, Lambda or SQS runners, a separate API) and something must see those runs live, such as GraphQL subscriptions (onTrain*, onDataChanged, onJunctionEvent), a SignalR hub or a browser, or a custom event handler. Also use when persisted operations are served by more than one node. Covers UseBroadcaster, UseRabbitMq, UseSignalRHub, MapTraxTrainEventHub, AddJunctionEvents, ITrainEventHandler, signing keys, AllowInsecureTransport, ExchangeName, SingleNode versus UseRabbitMqInvalidation, and "a subscriber or browser sees nothing from the workers".
metadata:
  internal: true
---

# Broadcast train events between processes

A run's lifecycle events start in the process that runs the train. A subscriber is connected to
some process, often a different one. The **broadcaster** carries events between processes, and
**sinks** deliver them to clients. RabbitMQ is the only transport Trax ships. SignalR and GraphQL
subscriptions are sinks: they deliver to clients, and they never carry an event from one process
to another. [How event broadcasting works](https://traxsharp.net/docs/effect/how-event-broadcasting-works)
explains the design.

The database stays the record. The bus is best effort, so anything that must not miss an event
reads it from the store.

## Decide first

1. **How many processes run trains?**

   | Shape | What it needs |
   |---|---|
   | One process runs trains and serves clients | No transport. GraphQL subscriptions get local runs from a lifecycle hook, and `UseSignalRHub()` alone delivers to browsers. |
   | Trains run anywhere else (workers, a schedule-only hub, remote runners, a second replica) | `UseBroadcaster(b => b.UseRabbitMq(...))` in **every** process that runs trains or serves subscribers, all with the same exchange and signing key. |

   [Deployment topologies](https://traxsharp.net/docs/reference/deployment-topologies) shows which
   shapes need it.

2. **Which sink do the clients use?**
   - GraphQL subscriptions come with `AddTraxGraphQL()` and need no extra registration.
   - The SignalR hub needs `UseSignalRHub()` plus `MapTraxTrainEventHub`.
   - A handler of your own implements `ITrainEventHandler`.

   The sinks differ in what they send:
   - A caller following a run it started reads `runProgress(runId)` on a `[TraxRunProgress]`
     train. Only the starter sees that run; everyone else gets `NOT_FOUND`
     ([Run progress](https://traxsharp.net/docs/sdk-reference/graphql-api/run-progress)).
   - GraphQL subscribers outside the operations view receive only `[TraxBroadcast]` trains.
     `[TraxBroadcast]` publishes **every run** of the train, whoever started it, to every subscriber
     its posture admits; `output` stays `null` for them unless the host opts the train in. Use it
     for a stream meant for everyone it admits, not for a user's own runs.
   - The SignalR sink sends every train to every client the hub admits, unless you filter it.

3. **Are persisted operations served by more than one node?** That needs a second, separate
   RabbitMQ setting. See [Persisted operations on several nodes](#persisted-operations-on-several-nodes).

## Steps

1. **Generate one signing key** (32 random bytes, base64-encoded) and keep it with the app's other
   secrets. Every process on the exchange reads the same key from configuration. Trax does not read
   a configuration key for it; your code passes it in. The docs and samples use
   `Trax:BroadcastSigningKey`. Pick one name and use it in every process.
2. **Register the same transport in every process.** Give the app its own `ExchangeName`.
   `UseRabbitMq(builder.Configuration, ...)` reads `ConnectionStrings:RabbitMq`, or `RabbitMq:Host`,
   `RabbitMq:Port`, `RabbitMq:UserName` and `RabbitMq:Password`. That second set is what `trax deploy`
   writes.

   ```csharp compile
   using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
   using Trax.Effect.Data.Postgres.Extensions;
   using Trax.Effect.Extensions;
   using Trax.Mediator.Extensions;

   var signingKey = Convert.FromBase64String(
       builder.Configuration["Trax:BroadcastSigningKey"]
           ?? throw new InvalidOperationException("Trax:BroadcastSigningKey is not set.")
   );

   builder.Services.AddTrax(trax =>
       trax.AddEffects(effects =>
               effects
                   .UsePostgres(connectionString)
                   .UseBroadcaster(b =>
                       b.UseRabbitMq(
                           builder.Configuration,
                           rabbit =>
                           {
                               rabbit.ExchangeName = "shop.lifecycle";
                               rabbit.SigningKey = signingKey;
                           }
                       )
                   )
           )
           .AddMediator(assembly)
   );
   ```

3. **Decide on TLS before the broker moves off localhost.** Plain `amqp://` is accepted only for a
   loopback host. A broker reached by name, such as `rabbitmq` in compose, needs an `amqps://` URI.
   On a network you trust, set `rabbit.AllowInsecureTransport = true` from configuration, the way
   the book's Shopfront does.
4. **Add the sinks on the hub.**
   - For GraphQL, mark a train whose callers follow their own runs with `[TraxRunProgress]`, and a
     train whose every run everyone its posture admits may watch with `[TraxBroadcast]` (both in
     `Trax.Effect.Attributes`). Ask the user which one a train is before marking it. Both read the
     same lifecycle events, so a run a worker executes reaches the hub's subscribers through the
     transport either way.
   - For SignalR, put the sink beside the transport, register `AddSignalR()`, and map the hub with
     an authorization posture:

   ```csharp compile
   using Trax.Effect.Broadcaster.RabbitMQ.Extensions;
   using Trax.Effect.Broadcaster.SignalR.Extensions;
   using Trax.Effect.Data.Extensions;
   using Trax.Effect.Data.Postgres.Extensions;
   using Trax.Effect.Extensions;
   using Trax.Mediator.Extensions;

   var signingKey = Convert.FromBase64String(
       builder.Configuration["Trax:BroadcastSigningKey"]
           ?? throw new InvalidOperationException("Trax:BroadcastSigningKey is not set.")
   );

   builder.Services.AddSignalR();
   builder.Services.AddAuthorization();
   builder.Services.AddTrax(trax =>
       trax.AddEffects(effects =>
               effects
                   .UsePostgres(connectionString)
                   .AddJunctionEvents()
                   .UseBroadcaster(b =>
                       b.UseRabbitMq(
                               builder.Configuration,
                               rabbit =>
                               {
                                   rabbit.ExchangeName = "shop.lifecycle";
                                   rabbit.SigningKey = signingKey;
                               }
                           )
                           .UseSignalRHub(sink => sink.WithJunctionEvents())
                   )
           )
           .AddMediator(assembly)
   );

   var app = builder.Build();
   app.UseAuthentication();
   app.UseAuthorization();
   app.MapTraxTrainEventHub(hub => hub.RequireRoles("Operator"));
   ```

   A browser on another origin is refused with `403` unless it is allowed. Either call
   `hub.AllowOrigins("https://app.example.com")`, or rely on the host's CORS default policy, which
   the hub uses when `AllowOrigins` is not called.
   [Push train events to browsers](https://traxsharp.net/docs/effect/push-train-events-to-browsers)
   covers the browser and .NET clients.
5. **Check every host connected.** Each host's startup log should show
   `RabbitMQ receiver started on exchange <name>, queue <queue>`. Then run a train on a worker and
   watch it arrive on the hub. A log line `RabbitMQ receiver dropped a message from exchange ...: signature ...`
   means the keys differ.

## Junction events

Each step of a run is reported only when all three of these hold:

- **The process that runs the train calls `AddJunctionEvents()`**, after the data provider. It is
  a compile error before one.
- **The step is an `EffectJunction`.** A plain `Junction` is never reported.
- **The sink asks for steps.**
  - GraphQL always does, through `onJunctionEvent(metadataId)`.
  - SignalR needs `WithJunctionEvents()` (or `WithJunctionAnswers()`). If you also call
    `OnlyForEvents(...)`, list the junction event types in it too, for example `JunctionStarted`
    and `JunctionCompleted`.

Steps travel on their own exchange, `<ExchangeName>.junctions`. A run's `Completed` can arrive
before its last step, so order steps by position, not by arrival.
[Junction events](https://traxsharp.net/docs/effect/junction-events) has the rest.

## Persisted operations on several nodes

`UsePersistedOperations` refuses to start until it gets exactly one of `SingleNode()` or
`UseRabbitMqInvalidation(...)`. It also refuses both together.

- **`UseBroadcaster` does not satisfy it.** `UseRabbitMqInvalidation` is a separate connection
  with its own `RabbitMqInvalidationOptions`. Its `SigningKey` (32 bytes or more) and
  `AllowInsecureTransport` follow the same rules as the broadcaster's. The docs keep that key
  under `Trax:InvalidationSigningKey`.
- **The invalidation exchange is fixed.** Every app uses
  `trax.persisted_operations.invalidation`, so two apps on one broker need a vhost each.
- **`SingleNode()` is a claim nothing checks.** A second replica makes it false. So does a CI
  uploader that writes the store through `AddPersistedOperationStore`, which takes the same
  `UseRabbitMqInvalidation` or `SingleNode()` choice.

[Turn on persisted operations, step 6](https://traxsharp.net/docs/api/turn-on-persisted-operations#6-run-more-than-one-node)
shows the registration.

## What clients can rely on

- **Delivery is best effort.**
  - The publisher queues up to 1024 events. When the queue is full, junction events are dropped
    first, then non-terminal events, so a run keeps its outcome.
  - An event can arrive twice.
  - Nothing is replayed after a reconnect.
- **Subscribe first, then queue.** Filter by `externalId`, set a timeout, and refetch from the store
  after every reconnect ([Watch a queued run](https://traxsharp.net/docs/api/watch-a-queued-run)).
- **Each host drops its own messages.** Every host stamps an instance id on what it publishes and
  ignores messages carrying it, so local runs are not delivered twice. That means an
  `ITrainEventHandler` sees only runs from other processes. If the host also runs trains, register
  the handler as a lifecycle hook too
  ([Write a headless event sink](https://traxsharp.net/docs/effect/write-a-headless-event-sink)).

## Known mistakes

- **SignalR alone on a hub with workers.** `UseSignalRHub()` registers Null transport classes when
  there is no real one, so the host starts and browsers see only the hub's own runs. Add
  `UseRabbitMq(...)` beside it on the hub, and on every worker.
- **The broadcaster on the hub only.** A worker without `UseBroadcaster` publishes nothing, and
  nothing reports that.
- **No signing key.** `UseRabbitMq` throws `ArgumentException` at registration:
  `RabbitMqBroadcasterOptions requires a SigningKey of at least 32 bytes ...`. Set the shared key.
  Call `AllowUnsignedMessages()` only for a broker nobody else can publish to.
- **Different keys in different processes.** Nothing fails. The receiver drops each message and
  logs a warning about once a minute.
- **`amqp://rabbitmq:5672` in compose.** This throws `The RabbitMQ broker rabbitmq is not reached over TLS ...`.
  Use `amqps://`, or set `AllowInsecureTransport` on a trusted network.
- **A wrong broker password or an unreachable broker.** The host starts, runs trains, and retries
  the connection forever (5 seconds, growing to 2 minutes). The only sign is a missing
  `receiver started` line, so check every host's log.
- **Two apps on the default exchange.** The default is `trax.lifecycle`, and a fanout exchange
  delivers to every bound process, so each app receives the other's events. Give each app its own
  `ExchangeName` (or vhost), and use the same name in every one of its processes.
- **A subscriber gets nothing from a train.** Outside the operations view, a GraphQL subscriber
  receives only `[TraxRunProgress]` runs it started (through `runProgress`) and `[TraxBroadcast]`
  trains. For a caller following its own run, mark the train `[TraxRunProgress]`; mark it
  `[TraxBroadcast]` only when every run may go to everyone its posture admits. Do not expose the
  operations surface just to get events.
- **`MapTraxTrainEventHub` without a posture or without `AddSignalR()`.** Both refuse to start.
  Choose `RequireAuthorization(...)` or `RequireRoles(...)`. `AllowAnonymous()` is only for a hub
  that nothing outside a trusted network can reach, and turning on anonymous access is the user's
  decision, not yours.
- **Steps never arrive.** Check, in order:
  1. `AddJunctionEvents()` on the worker that runs the train.
  2. The junctions are `EffectJunction`s.
  3. `WithJunctionEvents()` on the SignalR sink, and the junction event types in `OnlyForEvents`.
- **Treating the bus as the record.** A run's outcome and output are in `trax.metadata`. Reconcile
  from there, not from events.

## Read next

- [Broadcast events between processes](https://traxsharp.net/docs/effect/broadcast-events-between-processes):
  the hub and worker registrations, step by step.
- [UseRabbitMq](https://traxsharp.net/docs/sdk-reference/configuration/use-rabbit-mq),
  [UseBroadcaster](https://traxsharp.net/docs/sdk-reference/configuration/use-broadcaster) and
  [UseSignalRHub](https://traxsharp.net/docs/sdk-reference/configuration/use-signalr-hub): every
  option and default.
- [How subscriptions work](https://traxsharp.net/docs/api/how-subscriptions-work): `[TraxBroadcast]`,
  the operations view, and why clients refetch.
- [Implement a broadcast transport](https://traxsharp.net/docs/effect/implement-a-broadcast-transport):
  for a bus other than RabbitMQ.
- [SignalR Broadcaster](https://traxsharp.net/docs/samples/signalr-broadcaster) and
  [Content Shield](https://traxsharp.net/docs/samples/content-shield): samples that run it. The
  Energy Hub sample (`Trax.Samples/samples/DistributedWorkers`) is a hub with workers.
- Deploying the broker and sharing the key between services: `trax-deploy`.
- A host that will not start, or events that never arrive: `trax-troubleshoot`.
