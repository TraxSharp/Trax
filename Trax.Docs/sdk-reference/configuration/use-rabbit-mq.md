---
title: UseRabbitMq
description: "Reference for UseRabbitMq, the RabbitMQ broadcaster transport: its options, broker settings, signing, TLS, exchanges, delivery and RabbitMqTrainEventReceiver."
type: reference
area: effects
parent: Configuration
grand_parent: SDK Reference
nav_order: 51
package: Trax.Effect.Broadcaster.RabbitMQ
namespace:
  - Trax.Effect.Broadcaster.RabbitMQ.Extensions
  - Trax.Effect.Broadcaster.RabbitMQ
source:
  - Trax.Effect/src/Trax.Effect.Broadcaster.RabbitMQ/Extensions/RabbitMqBroadcasterExtensions.cs
  - Trax.Effect/src/Trax.Effect.Broadcaster.RabbitMQ/RabbitMqBroadcasterOptions.cs
  - Trax.Effect/src/Trax.Effect.Broadcaster.RabbitMQ/RabbitMqTrainEventReceiver.cs
---

# UseRabbitMq

The RabbitMQ transport for [UseBroadcaster](/docs/sdk-reference/configuration/use-broadcaster). Publishes lifecycle
events to a fanout exchange and receives them through a queue of the host's own.

## Signature

```csharp fragment
public static BroadcasterBuilder UseRabbitMq(
    this BroadcasterBuilder builder,
    string connectionString,
    Action<RabbitMqBroadcasterOptions>? configure = null
)

public static BroadcasterBuilder UseRabbitMq(
    this BroadcasterBuilder builder,
    IConfiguration configuration,
    Action<RabbitMqBroadcasterOptions>? configure = null,
    string name = "RabbitMq"
)
```

## Parameters

| Parameter | Type | Description |
|-----------|------|-------------|
| `connectionString` | `string` | The AMQP connection URI, such as `amqps://trax:secret@rabbitmq.internal:5671` or `amqp://guest:guest@localhost:5672`. Plain `amqp://` is refused for a host that is not loopback unless `AllowInsecureTransport` is set |
| `configuration` | `IConfiguration` | The host's configuration, read as [Reading the broker from configuration](#reading-the-broker-from-configuration) says |
| `name` | `string` | The name the broker's settings are under. Default `RabbitMq` |
| `configure` | `Action<RabbitMqBroadcasterOptions>?` | Changes the options below |

### RabbitMqBroadcasterOptions

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ConnectionString` | `string` | N/A | AMQP connection URI. It may leave out the user and password when `UserName` and `Password` carry them. |
| `UserName` | `string?` | `null` | The broker user, in place of the one in the URI |
| `Password` | `string?` | `null` | The broker password, in place of the one in the URI. Taken as it is: a `/`, `@`, `:` or `;` in it needs no encoding, which it would in a URI. |
| `ExchangeName` | `string` | `"trax.lifecycle"` | Fanout exchange name |
| `JunctionExchangeName` | `string?` | `ExchangeName` + `".junctions"` | Fanout exchange [junction events](/docs/effect/junction-events) are published to. Must differ from `ExchangeName`, or `UseRabbitMq` throws `ArgumentException`. |
| `PrefetchCount` | `ushort` | `64` | How many received events the receiver may hold unacknowledged at once. The broker holds the rest until the handlers acknowledge one, so a slow handler leaves events queued on the broker rather than in the receiving process. `0` (no limit) is refused: `UseRabbitMq` throws `ArgumentException`, and a directly constructed receiver throws `InvalidOperationException` from `StartAsync`. |
| `SigningKey` | `byte[]?` | `null` | The key every process on the exchange shares, at least `MinimumSigningKeyLength` (32) bytes. Required unless `AllowUnsignedMessages()` is called. See [Signing and transport](#signing-and-transport). |
| `PreviousSigningKeys` | `IList<byte[]>` | empty | Keys a message may also be signed with while the shared key rotates, each at least 32 bytes. Messages are always published with `SigningKey`. Needs a `SigningKey`. Rotate a key in three deployments: add the new key here everywhere, make it the current key with the old one here, then remove the old one. |
| `MaxClockSkew` | `TimeSpan` | 5 minutes | How far a signed message's timestamp may be from the receiver's clock, either way, before it is dropped, and how long a receiver remembers an accepted message id. Must be positive and at most one hour. |
| `AllowInsecureTransport` | `bool` | `false` | Accepts plain `amqp://` to a broker that is not on this machine. Set it only when the network to the broker is trusted. |
| `UnsignedMessagesAllowed` | `bool` | `false` | Whether `AllowUnsignedMessages()` was called. Read-only. |

| Method | Description |
|--------|-------------|
| `AllowUnsignedMessages()` | Without a `SigningKey`, publishes unsigned and accepts unsigned messages. Anyone who can publish to the exchange can then send every receiver any event, so the receiver logs a warning when it starts. Has no effect when a key is set. Returns the options. |

`UseRabbitMq` throws `ArgumentException` when there is neither a `SigningKey` nor a call to
`AllowUnsignedMessages()`, when the key is shorter than 32 bytes, or when the URI is plain `amqp://` to a host that is
not loopback without `AllowInsecureTransport`. The broadcaster checks the same when it is created, and a directly
constructed receiver throws `InvalidOperationException` from `StartAsync`, before it connects.

### Reading the broker from configuration

`UseRabbitMq(configuration)` reads the broker from the host's configuration, under `name` (`RabbitMq` by default):

| Setting | Environment variable | Meaning |
|---------|----------------------|---------|
| `ConnectionStrings:RabbitMq` | `ConnectionStrings__RabbitMq` | An AMQP URI. When it is set, it is the broker. |
| `RabbitMq:Host` | `RabbitMq__Host` | The broker's host, when there is no URI. Reached over plain `amqp://`, so a host that is not loopback needs `AllowInsecureTransport`; for TLS, give an `amqps://` URI without credentials instead. |
| `RabbitMq:Port` | `RabbitMq__Port` | The port with `RabbitMq:Host`. Default 5672. |
| `RabbitMq:UserName` | `RabbitMq__UserName` | The user, in place of any in the URI |
| `RabbitMq:Password` | `RabbitMq__Password` | The password, in place of any in the URI |
| `RabbitMq:SigningKey` | `RabbitMq__SigningKey` | The signing key, base64 of 32 or more random bytes (`openssl rand -base64 32`), the same in every process on the exchange |
| `RabbitMq:PreviousSigningKeys` | `RabbitMq__PreviousSigningKeys__0`, `__1`, ... | Keys still accepted while the signing key is rotated, each base64 |
| `RabbitMq:AllowInsecureTransport` | `RabbitMq__AllowInsecureTransport` | `true` sets `AllowInsecureTransport`. Any other value, `1` and `yes` among them, leaves it off |

A host that keeps a full URI in `ConnectionStrings:RabbitMq` connects as it did. `trax deploy` (compose, and
Kubernetes when RabbitMQ runs in the cluster) sets the host, user and password apart and no URI, so a generated password holding a `/` reaches the broker intact. With
neither the URI nor the host set, `UseRabbitMq` throws `ArgumentException` naming both. The persisted-operation
invalidation reads the broker the same way through `UseRabbitMqInvalidation(configuration, ...)`.

The `configure` callback runs after the settings are read, so it can set any of them itself. With no signing key from
either, and no `AllowUnsignedMessages()`, it throws `ArgumentException` naming `RabbitMq:SigningKey`. A key that is not
base64 throws `ArgumentException` naming the setting, never the value.

```csharp fragment
.UseBroadcaster(b => b.UseRabbitMq(builder.Configuration))
```

### Demo keys

A key published with a sample carries the text `do-not-use-in-production`. A host whose environment is not
Development, or that has no `IHostEnvironment`, refuses to start when its `SigningKey` or one of its
`PreviousSigningKeys`, read as UTF-8, contains it, as the JWT and API key schemes refuse their demo keys. The check
runs before any hosted service starts, and in a process exporting its client or deploy manifest.

## Returns

`BroadcasterBuilder`, for chaining a sink such as `UseSignalRHub()`.

## Behavior

Registers the options, the broadcaster as `ITrainEventBroadcaster` and a `RabbitMqTrainEventReceiver` as
`ITrainEventReceiver`, all singletons. The receiver binds the junction exchange only on a host with an
`IJunctionEventHandler` registered.

The RabbitMQ transport uses a **fanout exchange** so all connected hub instances receive every event. Each receiver creates its own exclusive, auto-delete queue. Every process bound to an exchange receives every event published to it, whichever application published it, so two applications on a shared broker with the same `ExchangeName` and vhost receive each other's events.

Publishing never waits on the broker. A lifecycle hook is awaited inside the train, so the broadcaster writes each event to a bounded queue (1024 events) and returns; one background sender publishes the queue in order.

Each publish waits for the broker's publisher confirm, for at most 5 seconds. An event the broker has not confirmed is sent again, so a receiver can occasionally see the same event twice, but an event lost on a connection that died while still reporting open is not counted as sent. An attempt that times out discards the connection as well as the channel. The exchange is declared on every channel the sender opens, so one deleted, or lost with a broker restart, is recreated.

While the broker is unreachable the sender retries the event it holds with a growing delay (1 second, doubling to 30), each connection attempt bounded at 5 seconds, and further events wait in the queue. An event the broker refuses, by closing the channel on it with a channel-level error (`403`, `404`, `405`, `406`) or by rejecting the publish, is tried 3 times, then dropped and logged as an `Error`, so a refusal that does not clear, such as an exchange of the same name declared with another type, does not hold up the events behind it.

When the queue is full, junction events give way first, then non-terminal events. A new junction event is dropped. A new `Started`, `StateChanged` or `DataChanged` event takes the place of the oldest queued junction event, or is dropped when none is queued. A new `Completed`, `Failed` or `Cancelled` event takes the place of the oldest queued junction or non-terminal event, and is dropped itself only when every queued event is terminal. So a run whose `Started` reached subscribers keeps its outcome, although a subscriber can see an outcome without the `Started` before it. The first drop logs a `Warning`, followed by a second one giving the count when the queue drains.

A connection the broker closed is disposed before it is replaced. On shutdown the broadcaster waits up to 5 seconds for queued events to be sent, and does not wait at all while it is failing to reach the broker. Delivery is best effort.

Stopping the receiver tolerates a connection the broker has already closed, for example when the broker restarts or another host sharing it shuts down first. When `TrainEventReceiverService` retries a receiver that failed to start, each new start closes and disposes the connection the previous attempt opened, and a start that fails partway releases what it opened.

### Signing and transport

With a `SigningKey`, the broadcaster signs every message it publishes, in a `trax-signature` header: HMAC-SHA256 over
the body, the exchange it is published to, a timestamp and a random message id. It signs again on each attempt, so
an event it resends carries a fresh timestamp. The receiver checks the signature before it reads the body, comparing
in constant time, and drops (rejects without requeue) a message whose signature is missing, does not match, or is
more than `MaxClockSkew` from its own clock. The first drop is logged as a `Warning`, and later ones go to `Debug`
until a minute has passed, when the next warning gives the count dropped since. A message signed for one exchange
does not verify on another.

Every process on the exchange needs the same key, so a hub and its workers are configured together. Generate it once
(32 random bytes), keep it with the other secrets, and read it from configuration:

```csharp fragment
opts.SigningKey = Convert.FromBase64String(configuration["Trax:BroadcastSigningKey"]!);
```

A receiver remembers the message id of each message it accepted until the message's timestamp is more than
`MaxClockSkew` old, and drops one it has already accepted, so a signed message copied and sent again within the window
is dropped as a replay. The memory is per process and holds at most 100,000 ids; when it is full, the id that would
expire soonest is forgotten first. A restarted receiver has forgotten what it accepted before. A resend by the
publisher is signed afresh, with a new id, so it is not a replay.

The receiver verifies against `SigningKey` and every key in `PreviousSigningKeys`, and the publisher signs with
`SigningKey` only, so a key rotates without dropping events: add the new key to `PreviousSigningKeys` on every
process, then make it `SigningKey` everywhere with the old key in `PreviousSigningKeys`, then remove the old key.

`AllowUnsignedMessages()` is the opt-out, for a broker no one else can publish to. With it and no key, nothing is
signed or checked, and the receiver logs a warning when it starts. Hosts move to a key together: a receiver with a
key drops what an unsigned publisher sends.

The connection URI must be `amqps://` unless the broker is on this machine (`localhost`, `127.0.0.0/8`, `::1`), since
the broker credentials in it and every event would otherwise cross the network in cleartext. `AllowInsecureTransport
= true` accepts plain `amqp://` to another host, and the receiver logs a warning when it starts.

### Junction events

On a host that calls [`AddJunctionEvents()`](/docs/sdk-reference/configuration/add-junction-events),
each step of a run is published to the junction exchange, `trax.lifecycle.junctions` by default.
It is used only where steps are: a publisher declares it when it first has a step to send, and a
receiver binds it only on a host with an `IJunctionEventHandler` registered, each on a channel of
its own. A junction exchange the broker refuses (one declared elsewhere with another type, say)
drops steps, logged, and never closes the channel train events use. After a failure on the junction
exchange the publisher drops steps untried for a backoff that starts at one second and doubles up to
a minute, then tries the exchange again, so a broken junction exchange costs the sender one attempt
per backoff rather than one per step. A receiver takes train events
only from the train exchange and steps only from the junction exchange, and drops anything that
arrives on the other. A receiver from a Trax version before junction events binds only the train
exchange, so it never receives one.

Hosts of mixed versions share a broker. A host binds the junction exchange once it has a junction
event handler; until one does, the steps a worker publishes reach no receiver. A worker without
`AddJunctionEvents` publishes no steps and its train events are unchanged.

A step and its run's own events travel through different exchanges, so a subscriber can see a
run's `Completed` before its last step. Each step carries its position and timestamps; order by
those.


### RabbitMqTrainEventReceiver

| Member | Description |
|--------|-------------|
| `RabbitMqTrainEventReceiver(options, logger)` | Opens no connection until `StartAsync` |
| `StartAsync(handler, ct)` | Checks the options first (as `UseRabbitMq` does) and throws `InvalidOperationException` before connecting when they are refused. Connects, declares the train exchange, binds a new exclusive, auto-delete queue to it (and to the junction exchange, on a channel of its own, when it binds that), and consumes. A delivery whose signature is refused never reaches `handler`. A delivery is acknowledged after `handler` returns; when the handler or deserialization throws, the error is logged and the delivery rejected without requeue. Throws `InvalidOperationException` when `PrefetchCount` is 0. A second call first closes what the previous one opened. |
| `StopAsync(ct)` | Stops consuming and closes the connection, tolerating one the broker already closed |
| `DisposeAsync()` | Stops and releases the connection |

## Example

```csharp compile
services.AddTrax(trax => trax
    .AddEffects(effects => effects
        .UsePostgres(connectionString)
        .UseBroadcaster(b => b.UseRabbitMq(rabbitMqConnectionString, opts =>
        {
            opts.ExchangeName = "my-app.lifecycle";
            opts.SigningKey = Convert.FromBase64String(configuration["Trax:BroadcastSigningKey"]!);
        }))
    )
    .AddMediator(typeof(IShipOrderTrain).Assembly)
);
```

## See also

- [UseBroadcaster](/docs/sdk-reference/configuration/use-broadcaster), [AddJunctionEvents](/docs/sdk-reference/configuration/add-junction-events)
- [Broadcast events between processes](/docs/effect/broadcast-events-between-processes)
