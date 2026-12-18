---
title: .NET client
description: "Reference for Trax.StateMachine.Client: driving a machine a host serves from Blazor, MAUI, WPF or another .NET service, by persisted id."
type: reference
area: machines
parent: State Machine API
grand_parent: SDK Reference
nav_order: 17
package: Trax.StateMachine.Client
namespace: Trax.StateMachine.Client
source:
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/ServerMachineController.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/ClientProblemCodes.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/MachineProblemKind.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/MachineProblem.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/MachineError.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/MachineStatus.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/MachineView.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/SendOutcome.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/SyncOutcome.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/ServerMachineOptions.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/IMachineServer.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/ServerSnapshot.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/ServerProblem.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/ServerAnswer.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/StreamMessage.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/StreamEndReason.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/GraphQLMachineServer.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/GraphQLMachineServerOptions.cs
  - Trax.StateMachine/dotnet/src/Trax.Client/GraphQLSubscriptionSocket.cs
  - Trax.StateMachine/dotnet/src/Trax.Client/ISubscriptionSink.cs
  - Trax.StateMachine/dotnet/src/Trax.Client/ISubscriptionSocket.cs
  - Trax.StateMachine/dotnet/src/Trax.Client/GraphQLSubscriptionSocketOptions.cs
  - Trax.StateMachine/dotnet/src/Trax.Client/SubscriptionErrorException.cs
  - Trax.StateMachine/dotnet/src/Trax.Client/SocketClosedException.cs
  - Trax.StateMachine/dotnet/src/Trax.Client/SocketUnavailableException.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/MachinePredictor.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/IMachinePredictor.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/IPartialPredictor.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Client/MachineShape.cs
---

# .NET client

`Trax.StateMachine.Client` drives one instance of a machine a host serves on its typed
[`machines` root](/docs/sdk-reference/graphql-api/machines), from any .NET frontend or service: Blazor WebAssembly,
.NET MAUI, Avalonia, WPF, or a service driving a machine on another host. It is the C# counterpart of the TypeScript
package's `ServerMachineController` and `createMachineServer`, and it passes the same client conformance transcripts.

```bash
dotnet add package Trax.StateMachine.Client
```

It references `Trax.StateMachine` and [`Trax.Client`](/docs/sdk-reference/client-api/dotnet-client), and nothing from
`Trax.Api`, so it fits a MAUI or Blazor WebAssembly app. It sends each operation by the persisted id the host's [client manifest](/docs/sdk-reference/statemachine-api/client-manifest)
lists, never a document of its own, so a host that requires persisted operations accepts it.

## Signatures

```csharp fragment
public sealed class ServerMachineController : IDisposable
{
    public ServerMachineController(ServerMachineOptions options);
    public static readonly IReadOnlyList<TimeSpan> DefaultRetryDelays;

    public MachineView View { get; }
    public event EventHandler? Changed;

    public Task StartAsync();
    public Task<SendOutcome> SendAsync(string trigger, JsonNode? input = null);
    public Task<SendOutcome> RetryAsync();
    public Task<SyncOutcome> SyncToAsync(
        string target,
        PlannedEvent? fields,
        IReadOnlyList<string> navigation);
    public bool CanSend(string trigger, JsonNode? input = null);
    public IReadOnlyList<string> AvailableTriggers();
    public void Dispose();
}

public sealed partial class GraphQLMachineServer : IMachineServer
{
    public GraphQLMachineServer(GraphQLMachineServerOptions options);
    public static readonly IReadOnlyList<TimeSpan> DefaultResubscribeDelays;
    public const int DefaultMaxResubscribeAttempts = 5;
    public static readonly TimeSpan DefaultRequestTimeout;
    public Task<ServerProblem?> DiscardAsync(string id, string requestId, CancellationToken cancellationToken = default);
}

public static class MachinePredictor
{
    public static IMachinePredictor FromIr(ClientManifestMachine machine);
    public static IMachinePredictor For<TState, TTrigger>(BuiltMachine<TState, TTrigger> machine)
        where TState : struct, Enum
        where TTrigger : struct, Enum;
}
```

## Members

### Driving an instance

| Member | What it is |
| --- | --- |
| `ServerMachineController` | Drives one instance. The server applies every transition; the controller predicts with the `Predictor`, if it has one, and shows the server's answer when it comes. Every operation is total: a refusal or a failed request is a `SendOutcome`, never an exception. |
| `StartAsync()` | Opens the instance: subscribes to its changes, then reads it, so no write falls between the two. Without an `Id` it starts one under `StartRequestId` and subscribes to the id the server minted. The task completes once the start or the first read has settled, its retries included. A second call returns the same task. |
| `SendAsync(trigger, input)` | Sends one event under a fresh request id, after every earlier one has settled. While it is pending, `View.Snapshot` is the prediction, and the prediction's canonical wire goes with the event as its `clientResult`. A trigger the machine does not declare as an event is refused at once and sent nowhere, with the code the engine refuses it with: `OUTCOME_BOUND` for an invoked train's outcome, `TIMER_BOUND` for a timer, `NO_TRANSITION` for any other. So is an input nested deeper than 512 arrays and objects, with `INVALID_INPUT`. |
| `RetryAsync()` | Resends what last failed under the same request id, so the server replays it rather than applying it twice: the start while there is no instance; for an instance opened by `Id`, a first read that failed past every retry, which it reads again and settles `Confirmed` with what it read; else the last event that failed, unless a later one was confirmed since. With nothing to resend it answers `Failed` with `NOTHING_TO_RETRY`. |
| `SyncToAsync(target, fields, navigation)` | Brings the server to where a page that ran ahead of it is: the state `target`, with the `fields` event applied, moving through the `navigation` triggers. See [Syncing](#syncing). |
| `CanSend(trigger, input)`, `AvailableTriggers()` | Whether the predictor allows a trigger from what is shown, and the triggers with an edge out of the shown state. Without a predictor, `CanSend` is true for any trigger with such an edge: the server decides. Both are false or empty before the first snapshot and once stopped. |
| `View`, `Changed` | The current `MachineView`, a new object on every change, and the event raised after each change. |
| `Dispose()` | Closes the stream, lets go of every request in flight and drops every late answer. Pending sends settle as `Failed` with `DISPOSED`, and a `StartAsync` still waiting on the start or the first read completes. |
| `DefaultRetryDelays` | 250 ms, 500 ms, 1 s, 2 s and 4 s: the delays between retries of `SERVER_OUTDATED` and of a failed read. |
| `ServerMachineOptions` | What the controller is built with: the `Machine` as the manifest lists it, the `Server`, an optional `Predictor`, the `Id` of an instance to open or the `StartInput` and `StartRequestId` to start one, `NewRequestId`, `RetryDelays`, each from zero to `int.MaxValue` milliseconds or the controller is refused when it is built, and `Time`, the device's clock (the system's when null). The predictor reads `Time` for a rule that compares an age: such an event is predicted with it, to show, and sent with no prediction, since the server decides with its own clock. A `NewRequestId` that throws fails what it was minting for, a send or the start, with `INVALID_REQUEST_ID`, sends nothing for it, and the controller carries on. |
| `MachineView` | `Status` (a `MachineStatus`: `Loading`, `Ready`, `Stopped`), the instance `Id`, the `Snapshot` shown, the `Confirmed` one, `RowId`, `Revision`, `DueAt`, `Pending`, `Problem`, `Error`, and `Unsaved`: true while a sync runs and after one that did not settle `Synced`, which a page holds a leave guard on. |
| `SendOutcome` | What one send came to: `Confirmed` with the server's `Snapshot`, `Refused` or `Failed` with the `Problem`, or `Stopped` with the `Error`. |
| `SyncOutcome` | What one sync came to: `Synced` with the server's `Snapshot`, `Superseded` by a later sync, `Unreachable`, `Exceeded`, `Invalid` with the `Trigger` or `Target` (or the `Code` of a fields input or a context nested too deep), `Refused` or `Failed` with the `Problem`, or `Stopped` with the `Error`. |
| `MachineProblem`, `MachineProblemKind` | The last refusal or transport failure: its `Kind` (`Rejected` or `Transport`), its `Code` and its `Message`. |
| `MachineError` | Why the controller stopped for good: its `Code` (`GONE`, `CLIENT_OUTDATED`, `UNAUTHENTICATED` or `FORBIDDEN` for a socket the host refused, `STREAM_LOST` for a stream the socket kept dropping, or `TRANSPORT_ERROR` for one with nothing left to follow it over), `Message`, and with `GONE`, `Deleted`: true when the instance was deleted, false when the server answered `NOT_FOUND`, which it answers alike for a missing instance and another caller's. |
| `ClientProblemCodes` | The codes the client reports itself: `Gone`, `TransportError`, `StreamLost`, `NothingToRetry`, `Disposed`, `NotReady` (`GONE`, `TRANSPORT_ERROR`, `STREAM_LOST`, `NOTHING_TO_RETRY`, `DISPOSED`, `NOT_READY`). `STREAM_LOST` stops the controller when the change stream was lost: the socket kept dropping it past `MaxResubscribeAttempts` tries in a row; read the instance again and follow it later. `NOT_READY` fails a send or a sync once a start or a first read has ended without an instance (the start was refused or failed, or the first read gave up) and none is being started or read. One made before `StartAsync`, or while the start or the first read is in flight, waits for it. Every other code is a [result code](/docs/sdk-reference/statemachine-api/result-codes). |

### Predicting

| Member | What it is |
| --- | --- |
| `MachinePredictor.FromIr(machine)` | The predictor built from the machine's IR as the manifest lists it, with an [`IrMachine`](/docs/sdk-reference/statemachine-api/ir-machine): no reference to the host's assembly, the way every language's client builds its machine. A snapshot the server sends is read trusting the custom state requirements it has no handler for. It holds no handler for any custom rule, so an event with an edge whose guard or reduction is custom, or that enters a state with a custom requirement, is sent with no prediction, and `CanSend` says only whether the state has an edge for it. |
| `MachinePredictor.For(machine)` | The predictor over a compiled machine's engine (`BuiltMachine`, what `MachineBuilder.Build` answers). Its `IrHash` is the SHA-256 of the machine's exported IR; the controller refuses one whose hash is not the manifest's, since the server would answer every request `CLIENT_OUTDATED`. |
| `IMachinePredictor` | What the controller predicts with: `IrHash`, `Advance`, `Rehydrate`, `Serialize`, `CanFire`, `AvailableTriggers` and `Plan`, each the engine's own. |

`FromIr` is the usual choice: the app needs only the manifest. It has no handler for a custom rule, so an event whose
prediction depends on a custom guard, custom state requirement or custom reduction goes with no `clientResult`, and the
view shows the server's answer when it comes rather than a guess. `For` suits an app that already compiles the host's
machine, and custom rules then predict with their C# handlers. Without a predictor the app shows each event once the
server answers it.

### Talking to a host

| Member | What it is |
| --- | --- |
| `IMachineServer` | The seam the controller drives: `StartAsync`, `EventAsync`, `GetAsync` and `Subscribe`. A refusal is an answer; a failed request throws, and the controller reports it as `TRANSPORT_ERROR`. A `Subscribe` that throws stops the controller with `TRANSPORT_ERROR`, as a stream with nothing left to follow it over does. |
| `GraphQLMachineServer` | The `IMachineServer` over a host's typed `machines` root. It POSTs `{ id, variables }` for each operation through `TraxHttpTransport.PostAsync`, keeping only the variables its document declares, and subscribes to `<machine>Changed` by id. An event is sent only when the machine declares its trigger, and never as the `start`, `get`, `discard` or `changed` document; any other is refused without a request, as the engine refuses it. `CLIENT_OUTDATED` and `SERVER_OUTDATED` are answers; any other GraphQL error, or a response with no GraphQL answer in it, throws, and so does an answer whose `context` is neither an object nor null (a push with one is dropped). A stream that ends without saying why is subscribed again after `ResubscribeDelays` (`DefaultResubscribeDelays`: 1, 2, then 5 seconds; each is a step the wait is drawn at random from, between half of it and the whole, so instances a host dropped together do not all come back together), which start over once a stream has delivered a second snapshot (its first is always the instance as it is; a reload push does not count); a socket or a stream the host refused is not, nor a stream whose handler threw, which ends with `TRANSPORT_ERROR`. A stream subscribed again `MaxResubscribeAttempts` times in a row (`DefaultMaxResubscribeAttempts`, 5) without a stream delivering a change, gone or a reload is lost: it delivers `Ended` with `STREAM_LOST` and is not subscribed again. `DiscardAsync` deletes one of the caller's instances, and answers null when it is gone, or the refusal; a request that fails, an answer it cannot read, and one that neither says it was discarded nor gives a problem answer `TRANSPORT_ERROR`. It never throws, unless its cancellation token is cancelled. |
| `GraphQLMachineServerOptions` | `Http`, the `HttpClient` the requests go through (set its authentication on it, as for any other; its own `Timeout` still bounds each request, body included), which must not follow redirects: build it on a `SocketsHttpHandler` or `HttpClientHandler` with `AllowAutoRedirect = false`, behind any delegating handlers, as in `new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })`. A client whose handler follows redirects, `new HttpClient()` among them, is refused when the server is built, and so is one whose handler at the end of its chain is of another kind unless `HandlerFollowsNoRedirects` is set; each delegating handler before it must pass every request on once to the handler after it and send none of its own, since the check reads only the handler at the end; an answer from another host than the endpoint's fails the request; the GraphQL `Endpoint`; the `Machine` from the manifest, with its documents, `changed` among them; the `Socket`, an `ISubscriptionSocket` from `Trax.Client`; `ResubscribeDelays`, each from zero to `int.MaxValue` milliseconds or the server is refused when it is built; `MaxResubscribeAttempts`, how many times in a row a dropped stream is subscribed again without a stream delivering anything before it is lost (`DefaultMaxResubscribeAttempts`, 5; the count starts over each time a stream delivers a change, gone or a reload, and not when a subscribe goes out or a stream ends with errors before it delivers; null subscribes again for as long as the stream is wanted, zero ends it at the first drop, and one below zero is refused when the server is built); `TerminalStreamErrors`, the codes of a stream error that stop the controller for good beside the host's own refusals (a generated client lists `CONNECTION_CHANGED`, say); `MaxResponseSize`, the largest body read from an answer (16 MiB); `RequestTimeout`, how long one request may take, body included, before it fails as a transport failure (`DefaultRequestTimeout`, 30 seconds; the shorter of it and the `HttpClient`'s `Timeout` holds; `Timeout.InfiniteTimeSpan` leaves only the client's, and any other must be positive and at most `int.MaxValue` milliseconds, about 24.8 days, or it is refused when the server is built); and `AllowInsecureTransport`, without which an `http` endpoint that is not loopback is refused. |
| `ServerAnswer`, `ServerSnapshot`, `ServerProblem` | An answer: the instance `Id` on a start, the `Snapshot` the server stored or the `Problem` it refused with (`Of` and `Refused` build one). A `ServerSnapshot` is the `State`, its `Context` with no null member, the `Revision` (null when the store records none, which the controller takes and cannot order), the incarnation `RowId`, and `DueAt`, which counts only when `DueAtKnown`. |
| `StreamMessage` | What a change stream delivers: `Changed` with the `Snapshot`, `Gone` (with `NotFound` when the server answered `NOT_FOUND`), `Reload`, `ClientOutdated`, `Refused` with the `Code` and `Message` of a stream the host turned away (`UNAUTHENTICATED` or `FORBIDDEN` for a socket or a stream the host refused, a code of `TerminalStreamErrors`), or `Ended` with the `Reason`, `Code` and `Message` of a stream that ended for good any other way: `Lost` and `STREAM_LOST` for one the socket kept dropping past `MaxResubscribeAttempts`, `Failed` and `TRANSPORT_ERROR` for a socket that was disposed, a stream whose handler threw, or one the socket's `Subscribe` threw on when subscribing again. Each message's `EndReason` says why the stream ended, or is null when it goes on (`Changed`, `Reload`). A push the client cannot read is dropped and delivered as `Reload`. |
| `StreamEndReason` | Why a stream ended for good, the same four in the C#, TypeScript and Rust clients: `Completed` (`Gone`: the host finished it), `Refused` (`Refused` and `ClientOutdated`: the host turned the caller away; never subscribed again), `Lost` (`Ended`, `STREAM_LOST`) or `Failed` (`Ended`, `TRANSPORT_ERROR`). |

The socket is `Trax.Client`'s, in the namespace `Trax.Client`: `GraphQLSubscriptionSocket`, its options, the
`ISubscriptionSocket` and `ISubscriptionSink` seam (`Subscribe(payload, sink)`, and the sink's `Next`, `Error`,
`Complete` and `Started`), `SocketClosedException` and `SubscriptionErrorException`. The
[`Trax.Client` reference](/docs/sdk-reference/client-api/dotnet-client#the-socket) describes them. The server subscribes
with a payload of the `changed` document's persisted `id` and the instance id as its `variables`. A
`SocketClosedException` whose `CloseStatus` is 4401 or 4403, or whose `HttpStatus` is 401 or 403, is the host refusing
the socket: subscribing again would get the same answer, so the stream delivers `Refused` (`UNAUTHENTICATED` for 4401
and 401, `FORBIDDEN` for 4403 and 403, with the exception's message, which names the code) and is not subscribed
again. A host can also refuse one subscription on a socket it accepted (an expired token, an anonymous socket): a `next`
or an `error` whose first GraphQL error is coded `TRAX_AUTHORIZATION` or `AUTH_NOT_AUTHORIZED` delivers `Refused` with
`FORBIDDEN`, one coded `AUTH_NOT_AUTHENTICATED` with `UNAUTHENTICATED`, and one coded `CLIENT_OUTDATED` delivers
`ClientOutdated`; a code among `TerminalStreamErrors` delivers `Refused` with that code and the error's message. None
of them is subscribed again. A `SocketUnavailableException`, a socket that was disposed and follows no more
subscriptions, delivers `Ended` with `Failed` and `TRANSPORT_ERROR` and is not subscribed again either, and so does a
socket whose `Subscribe` throws when the stream is subscribed again. A push the client cannot
read (not an object, a member of the wrong type or given twice, a revision that is not a whole number from zero, a due
time that is not an instant) is dropped and delivered as `Reload`, so the controller reads the instance again and the
stream goes on. Every other `Error` the socket
raises, and every `Complete`, is a stream that ended without saying why, which it subscribes to again after
`ResubscribeDelays`, at most `MaxResubscribeAttempts` times in a row without a stream delivering a change, gone or a
reload. A subscription starting (the socket calls the sink's `Started` once its subscribe goes out over an acknowledged
connection) does not count, nor does a push with only errors. Past that the stream delivers `Ended` with `Lost` and
`STREAM_LOST`.

## Behavior

The controller behaves as the TypeScript `ServerMachineController` does, and the client conformance kit
(`Trax.StateMachine/conformance/client/`) holds both to the same transcripts.

- **Ordering.** Every snapshot, pushed or answered, carries its revision; one at or below the revision held is dropped.
  An answer with no revision is applied and not ordered.
  A push of another incarnation (the instance was deleted and created again) makes the controller read the instance
  again rather than compare revisions across incarnations. After a `CLIENT_DIVERGENCE` the instance is read again,
  and nothing queued is sent until that read answers, so the next event is predicted from what the server holds.
- **Effects.** An event bound to the machine's effect is sent with no prediction, and nothing queued after it is
  predicted until it answers. So is an event with an edge that rests on a custom rule the predictor has no handler
  for.
- **Syncing.** `SyncToAsync` plans with the predictor's [planner](/docs/sdk-reference/statemachine-api/ir-machine#planning),
  or the machine built from the manifest's IR when there is no predictor. It plans from what the server confirmed once
  nothing is queued, in flight or being read, sends the plan's first event as `SendAsync` does, and plans again from
  each answer until the plan is empty. An `Undetermined` plan sends its events, then its trigger with no prediction.
  Once the server has confirmed the fields event in the target, a plan from there that is `Undetermined` on the fields
  trigger alone (it rests on a custom rule) settles `Synced`. A `GUARD_FAILED`, `NO_TRANSITION`, `CLIENT_DIVERGENCE` or `CONFLICT` reads the instance and plans again once per
  sync; a second settles it `Refused`. A sync started while another runs supersedes it: the older settles
  `Superseded` once its event in flight answers, and sends nothing more. No sync sends more than twice the machine's
  states in events; past that it settles `Exceeded`.
- **Timers** are the server's: `DueAt` is shown and never fired. An answer that does not know it keeps the one held
  while the state stays; entering a timed state without one reads the instance once for it.
- **Stopping.** A gone instance, `CLIENT_OUTDATED`, a socket or a stream the host refused (`UNAUTHENTICATED` or
  `FORBIDDEN`), a stream error coded with one of `TerminalStreamErrors`, a socket that follows no more subscriptions
  or throws on a resubscribe, and a stream whose handler threw (`TRANSPORT_ERROR`), and a stream the socket kept dropping
  past `MaxResubscribeAttempts` (`STREAM_LOST`) stop the controller for good, and every queued send settles
  `Stopped`. A push the client cannot read stops nothing: it is dropped and the instance read again. A snapshot the predictor cannot read stops it
  as `CLIENT_OUTDATED` too.
- **Transport.** An endpoint must be `https` (`wss` for the socket) unless its host is loopback (`localhost`,
  `127.0.0.0/8`, `::1`). Any other `http` or `ws` endpoint throws when the server or socket is built, since whatever
  authenticates the client would travel in cleartext; `AllowInsecureTransport` accepts it on a network you trust.
  An answer larger than `MaxResponseSize` fails its request as a transport failure, and a socket message larger than
  `MaxMessageSize` fails the connection, which is subscribed again; neither is read into memory first.
- **Threads.** The controller works on one exclusive scheduler, so it handles one thing at a time whichever thread calls
  it. `Changed` is raised there, after the sends a change settled are settled: read `View` and marshal to the UI
  thread in the handler, and do not block on the controller from it. A handler that throws is reported to `Trace` and
  stops neither the controller nor the handlers after it.

## Example

```csharp compile
var manifest = ClientManifest.Read(await File.ReadAllTextAsync("manifest.json"));
var turnstile = manifest.Machines.Single(m => m.Id == "turnstile");

await using var socket = new GraphQLSubscriptionSocket(
    new GraphQLSubscriptionSocketOptions { Endpoint = new Uri("wss://shop.example/trax/graphql") }
);
// The client must not follow redirects.
using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
var server = new GraphQLMachineServer(
    new GraphQLMachineServerOptions
    {
        Http = http,
        Endpoint = new Uri("https://shop.example/trax/graphql"),
        Machine = turnstile,
        Socket = socket,
    }
);

using var controller = new ServerMachineController(
    new ServerMachineOptions
    {
        Machine = turnstile,
        Server = server,
        Predictor = MachinePredictor.FromIr(turnstile),
    }
);
await controller.StartAsync();

var outcome = await controller.SendAsync("Coin", new JsonObject { ["coin"] = "quarter" });
// SendOutcome.Confirmed when the server stored it; Refused, Failed or Stopped otherwise, never a throw
```

### Syncing

```csharp fragment
var outcome = await controller.SyncToAsync(
    "Review",
    new PlannedEvent("Update", new JsonObject { ["name"] = "Ada", ["email"] = "ada@example.com" }),
    ["Begin", "Next", "Back"]);
// SyncOutcome.Synced once the server holds Review with those fields; View.Unsaved is false again
```

## See also

- [TypeScript package](/docs/sdk-reference/statemachine-api/typescript-package), the same client for a web page.
- [Client manifest](/docs/sdk-reference/statemachine-api/client-manifest), where the documents come from.
- [The machines root](/docs/sdk-reference/graphql-api/machines), the operations the client sends.
- [Result codes](/docs/sdk-reference/statemachine-api/result-codes), the codes every answer carries.
