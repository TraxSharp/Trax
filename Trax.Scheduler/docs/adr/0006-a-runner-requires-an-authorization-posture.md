---
authors: [Theauxm]
areas: [scheduling, platform]
status: accepted
---

# A runner requires an authorization posture and runs only registered trains

A runner (`UseTraxJobRunner`, `UseTraxRunEndpoint`, `SqsJobRunnerHandler`, `TraxLambdaFunction`)
runs what it is sent as trusted infrastructure: the scheduler already authorized the work, so the
runner skips the authorization of the train it is sent, inside a trusted execution scope, and runs
that train outside the scope, where what the train queues or runs in turn is checked as anywhere
else. Every runner entry point
therefore refuses to start until the host says who may send it work, and a runner only ever
deserializes into the input type of a train it has registered.

## Status

**Accepted.**

## The posture

`AddTraxJobRunner(runner => ...)` configures one of three, checked when the entry point starts
(mapping the endpoint, building the Lambda function's services, handling the first SQS batch):

| Posture | Where it applies | What the runner does |
| --- | --- | --- |
| `SigningKey` | every entry point | verifies a `Trax-Signature` over the exact body before reading it |
| `AuthorizationPolicy` | the two ASP.NET endpoints | applies the named policy with `RequireAuthorization` |
| `AllowUnsignedRequests()` | every entry point | accepts anything, and logs a warning naming the entry point at startup |

The signing key is the default recommendation, and the only posture that works on every transport.
A policy cannot apply to an SQS message or a direct Lambda invocation, so a runner configured with
only a policy refuses to start there rather than falling back to accepting everything.

`AddTraxJobRunner()` with no argument still exists, because a host can need `ITraxScheduler`
without mapping a runner (the GameServer API sample does). It registers no posture, so mapping an
endpoint afterwards fails at startup with a message naming the three choices.

**`TraxLambdaFunction`'s local routes take their own posture.** `RunLocalAsync` serves the
function over HTTP for development, on whatever address the host listens on. A signing key
applies there as everywhere. `AllowUnsignedRequests()` is a posture for the Lambda invocation
entry point, which only callers the function's IAM policy admits can reach, so over HTTP it is
honoured only in the `Development` environment, and there only for a caller on the loopback
address; any other request is refused with 401. Loopback alone was the first answer; the environment
check keeps a deployed build from serving the routes unsigned at all. A function that serves the local routes unsigned under another environment
name says so in code, by overriding `AllowUnsignedLocalDevelopmentRequests`, which lifts the
environment check and not the loopback one. A developer who calls the local routes from another
machine or a container gives the function a signing key.

**`ITraxRequestHandler` verifies nothing.** It is the step behind the entry points, and trusts the
authorization of what it is handed. It stays public, because the separately shipped
Trax.Runner.Lambda and Trax.Scheduler.Sqs call it and a test swaps it for a fake, but it is hidden
from IntelliSense and its documentation says a caller must have verified the request first. The
alternative, a verification result only the verifier can create and the handler requires, changes
the signature every entry point and every fake implements, for a type no host calls directly.

## Reading an HTTP request

The two ASP.NET endpoints and the local Lambda routes read a request the same way, through
`RunnerRequestVerifier.ReadVerifiedBodyAsync`. With a signing key, the `Trax-Signature` header is
checked first: missing, malformed or, for a request that must be fresh, stale is a 401 before any
of the body is read. The body is then read up to `TraxJobRunnerOptions.MaxRequestBodyBytes`
(default 8 MiB; 413 past it, whether or not the request declared its length), verified, and only
then parsed. A refused request is logged as a warning at most once a minute, with the number
refused since the last one, and at Debug otherwise.

## The signature

`v1,t=<unix seconds>,n=<128-bit hex nonce>,s=<base64 HMAC-SHA256>`, keyed with a secret of at least
32 bytes that the scheduler (`SigningKey` on `RemoteWorkerOptions`, `RemoteRunOptions`,
`LambdaWorkerOptions`, `LambdaRunOptions`, `SqsWorkerOptions`) and the runner share. The MAC covers
a version, the purpose (`execute` or `run`), the timestamp, the nonce and the body bytes, so a
signature for one endpoint does not verify on the other and a body cannot be changed under it. It
travels in the `Trax-Signature` HTTP header, the `Signature` property of a `LambdaEnvelope`, or an
SQS message attribute of the same name. None of these touch the JSON body, so
[0001](./0001-remote-execution-is-a-json-wire-contract.md)'s contract is unchanged; a runner without
a key ignores the header, and an older runner ignores the envelope property.

**Freshness depends on the transport.** An HTTP request and a synchronous Lambda `Run` must carry a
timestamp within `MaxClockSkew` (five minutes by default) and a nonce the runner has not accepted
in that window. SQS and an asynchronous Lambda `Execute` are checked for the MAC only, because
both transports redeliver the same message by design, and refusing the redelivery would turn a
retry into a lost job. What stops a redelivered `Execute` running twice is the job's metadata row:
`JobRunnerTrain` runs only a `Pending` row, and only with the input of the train the row names.

The scheduler signs each HTTP retry afresh, so a retry is never refused as a replay of the attempt
before it.

**A key rotates without a gap.** Each side signs with its current `SigningKey` only, and verifies
against it or any of its `PreviousSigningKeys` (on `TraxJobRunnerOptions` for requests,
`RemoteRunOptions` for a run's answer; the sandbox channel's `SandboxClientOptions` and
`SandboxLauncherOptions` do the same). Every key compared is compared in constant time, and each
must be at least 32 bytes. A rotation is three deployments: add the new key as a previous key
everywhere, make it the current key everywhere with the old one as previous, then drop the old
one. The runner signs its answer with its current key, so the middle step is safe only after the
first has reached the scheduler.

**A run's answer is signed back.** The scheduler acts on what a run returns (its output, or its
failure), so a signing runner signs that too: `Trax-Response-Signature`, `v1,s=<base64
HMAC-SHA256>` under the same key, over the purpose, the nonce of the request it answers and the
exact body. Binding it to the nonce means an answer only verifies for the attempt it was made for.
A scheduler with a key refuses an unsigned or mismatched answer as a failed run; a runner without
one answers unsigned, as it reads unsigned. Like the request's, the signature is a header, so
[0001](./0001-remote-execution-is-a-json-wire-contract.md)'s body is unchanged; the cost is the
upgrade order, runner first, since a scheduler on the release that checks it refuses an older
runner's answers. A queued job's answer is not signed: the job's metadata row, not the answer, is
the record of what ran.

**What the response signature does not cover.** It authenticates a success body for the request
it answers. The status code, the other headers and the body of a non-success answer are not
authenticated, and cannot be: a refusal by the runner's posture (401, 413), a proxy's 502 and a
gateway's 429 are written before or outside anything that holds the key. The scheduler therefore
reads a non-success status only as a failed run, retries 429, 502 and 503, and keeps the start of
the body for the log; none of them can make a run succeed or carry an output. In cleartext they
could still be forged to fail or delay runs, so `UseRemoteRun` and `UseRemoteWorkers` refuse an
`http://` base URL to a host that is not loopback unless the options set `AllowInsecureTransport`,
the name the RabbitMQ options and Trax.Client use for the same choice. A run's answer is read up
to `RemoteRunOptions.MaxResponseBodyBytes` (16 MiB by default) before its signature is checked,
and a larger one fails the run.

## Only registered trains

A queued job's request names its input type. The runner looks that name up among the input types
of its registered trains and refuses anything else; it never loads a type by the name it was sent.
`LoadMetadataJunction` then resolves the registered train the row names and refuses the row when
there is none, or when that train does not take the input, before anything touches the row, so the
row stays `Pending`. The train the row names is the one that runs (`ITrainBus.RunByNameAsync`),
since two trains may take the same input type. On the scheduler side, a remote run's
output is read into the output type the caller expects, not a type the response names. When that
type is an interface or abstract, and so cannot be read into, the response's type name picks an
implementation of the expected type: only a concrete type already loaded in the scheduler's process
that implements it, matched by name, and only one the train's author put in reach: a type in the
expected type's own assembly, in the train's assembly (its interface's or its class's), or named by
a `[JsonDerivedType]` on the expected type. Nothing is loaded by the name a response gives, and a
name that matches no such implementation is refused. Any loaded implementation was the rule until
2026-12-04; it let a response pick a framework or library type that happened to implement the
expected one (a `Stream`, an `IDisposable`), whose constructor and setters then ran on the
response's JSON.

Registered does not include the scheduler's own trains (`AdminTrains`: the ManifestManager, the
JobDispatcher, the JobRunner and the two cleanup trains). They are registered on any host that
also runs the scheduler, but the scheduler starts them itself, in its own process, and never sends
one to a runner. The run path refuses a train name that is, or could resolve to, one of them, and
`LoadMetadataJunction` refuses a job whose row names one, leaving the row `Pending`. A host
train that shares a scheduler train's short name still runs by that name.

The scheduler's own stored names follow the same rule. The dispatcher resolves a work queue row's
input type, and `LocalWorkerService` a background job's, among the registered trains' input types
rather than by loading the name, so no path that turns a name back into a train input loads a type
by it. The `TypeResolver` that loaded one is deleted.

## What a runner sends back

A `TrainException`'s message is Trax's own account of a failure (see central `docs/0020`) and still
travels. Any other exception is reported by its type alone, with a fixed message, and no stack trace
leaves the runner; the train's metadata row and the runner's log hold the detail.

## Alternatives

**Leave authentication to the host**, as before. It was documented, and it meant a runner mapped by
copying the docs accepted work from anyone who could reach it. A runner is the one place a request
skips train authorization, so an unconfigured one is the wrong default.

**Check the host's own conventions at request time**, accepting `.RequireAuthorization()` chained
onto the returned builder. The conventions are applied after the mapping call returns, so the check
could only run lazily, on the first request, not at startup. A bare `.RequireAuthorization()` also
admits any authenticated principal of the host's schemes, which on a host that shares the API's user
JWT scheme is every end user. Naming the policy in the runner options makes it visible and makes the
startup check possible.

**Mutual TLS or a network boundary.** Both are good and neither is portable across HTTP, SQS and
Lambda. A host that has one uses `AllowUnsignedRequests()` and says so in its log.

**A shared nonce store.** Left out when this was recorded, with the nonce memory per process.
[0009](./0009-a-runner-shares-its-accepted-nonces-through-the-database.md) has since put the nonces
in the Trax database by default, shared by every instance of a runner.

## Consequences

**Upgrading a runner is a breaking deployment step.** A runner that mapped the endpoints with no
posture fails to start on the release that carries this, until the host picks one. That is the
intent: the failure is at startup, with the fix in the message, rather than a silent change in who
can run trains.

**The key has to reach both processes.** It is a secret like any other. Rotating it is the
three-step deployment above; skipping the first step (swapping the current key on one side
before the other holds it as a previous key) fails dispatches in between.

**Clocks matter.** A scheduler and runner more than `MaxClockSkew` apart refuse every synchronous
request as stale.

## Exemplars

- `RunnerRequestSigningTests` covers the signature, the verdicts (missing, invalid, wrong purpose,
  stale, replayed), the posture check and its startup warning, and the HTTP senders signing each
  attempt. It also pins rotation: a request signed with a previous key verifies, one with an
  unknown key does not, the answer is signed with the current key, and a short previous key or
  previous keys without a current one are refused. `SandboxChannelSignatureTests` and
  `SandboxLauncherOptionsTests` pin the same for the sandbox channel and the launcher's
  configuration.
- `JobRunnerEndpointTests` maps the endpoints with no runner, with no posture, with a policy and
  with a key, and checks the refusals and that no message or stack trace is returned. With a key a
  run's answer carries a response signature that verifies for its request and that
  `HttpRunExecutor` reads; with the unsigned posture it carries none. `RunnerRequestSigningTests`
  refuses an unsigned answer, one signed for another request and one whose body changed, and reads
  the answer to the last attempt after a retry. `RemoteRunnerTransportTests` refuses an
  `http://` base URL off loopback without `AllowInsecureTransport`, fails a run whose answer is
  over `MaxResponseBodyBytes`, declared or streamed, and reads only the start of an error body. It also
  pins the reading order: a missing, malformed or stale signature is a 401 with a body stream
  that throws if read, a body over `MaxRequestBodyBytes` is a 413 with or without a declared
  length, and repeated refusals are one warning.
- `JobRunnerTrainTests` runs a `Pending` row with another train's input and asserts the refusal
  leaves the row `Pending`.
- `RunnerRefusesSchedulerTrainsTests` sends each scheduler train's full and short name to the run
  path and a `Pending` row of one to the job runner, and asserts nothing ran and the row stayed
  `Pending`; `TraxRequestHandlerTests` checks a host train sharing a short name still runs.
- `RemoteRunTrustTests` runs a gated train through the run path, and a train whose junction queues
  a gated train, and asserts the first runs, the second is refused with nothing queued, and a
  junction sees no trusted scope. It and `JobRunnerEndpointTests` also check that a runner whose
  `ITrainExecutionService` replaces the mediator's, and so runs with no trusted scope, warns when
  its run entry point starts.
- `StoredInputTypeResolutionTests` gives the dispatcher and the local worker a stored input type
  that no train takes and asserts nothing is constructed from it; `RegisteredInputTypesTests`
  covers the name matching itself.
- `RemoteRunOutputTests` pins which type a remote run's output is read into: the expected type when
  it is concrete, otherwise only a loaded implementation of it that the response names, from the
  expected type's assembly, the train's or a `[JsonDerivedType]`, and refuses one from elsewhere. Both run
  executors read through it, and `HttpRunExecutorTests.cs` and `LambdaRunExecutorTests.cs` cover the
  same cases end to end.
- `SqsJobRunnerHandlerTests` and `TraxLambdaFunctionTests` cover the same posture on the SQS and
  Lambda paths, including a redelivered `Execute` running again and a repeated `Run` refused.
  `TraxLambdaFunctionTests` also pins the local routes: unsigned from another address refused,
  unsigned outside `Development` refused unless the function opts in, from loopback in
  `Development` served, a signed request served from anywhere, the header checked before the body
  and the size limit.
- [Remote Execution](/docs/scheduler/remote-execution) is the rule this produces.

Not covered: nothing checks that a host does not call `ITraxRequestHandler` from an entry point
of its own. Sharing nonces across runner instances is
[0009](./0009-a-runner-shares-its-accepted-nonces-through-the-database.md)'s, and its guards are named there.

## Changelog

- **2026-12-04**: An interface or abstract output is read only into an implementation from the
  expected type's assembly, the train's, or a `[JsonDerivedType]` on the expected type, not any
  loaded one.
- **2026-12-04**: The runner, the remote run's answer and the sandbox channel verify against
  `PreviousSigningKeys` as well as the current key, so a key rotates in three deployments without
  failed dispatches.

- **2026-10-27**: A runner whose `ITrainExecutionService` is not the mediator's logs a warning
  when its run entry point starts, since every gated remote run is then refused.
- **2026-10-27**: The response signature is documented as covering a success body only.
  `UseRemoteRun` and `UseRemoteWorkers` refuse plain `http://` off loopback without
  `AllowInsecureTransport`, and a run's answer is read only up to `MaxResponseBodyBytes`.

- **2026-10-23**: A signing runner signs a run's answer, bound to the nonce of the request it
  answers, and `UseRemoteRun` with a key refuses an answer that does not verify. The local Lambda
  run route signs it the same way.
- **2026-10-23**: The local Lambda routes honour an unsigned posture only in the `Development`
  environment, or when the function overrides `AllowUnsignedLocalDevelopmentRequests`, and still
  only for loopback callers. The separate opt-in this record had turned down is the override.
- **2026-10-23**: The run path's trusted scope covers only the authorization of the train the
  request names; the train runs outside it, so a gated train it queues or runs is checked, and a
  junction reading `IsTrusted` sees false. It used to cover the whole run.
- **2026-09-30**: The HTTP entry points check the signature header before reading the body, hold
  the body to `MaxRequestBodyBytes`, and log refusals as one warning a minute. The local Lambda
  routes honour an unsigned posture only for loopback callers. `ITraxRequestHandler` is hidden
  and documented as verifying nothing.
- **2026-09-30**: The unused `TypeResolver` is deleted.
- **2026-09-30**: The job path resolves and runs the train the row names, not the train registered
  for the input type.
- **2026-09-27**: The per-process nonce memory is replaced by a shared store, recorded in
  [0009](./0009-a-runner-shares-its-accepted-nonces-through-the-database.md).
- **2026-09-27**: A runner refuses the scheduler's own trains on the run path and the job path.
- **2026-09-27**: The dispatcher and the local worker resolve stored input type names among the
  registered trains' inputs too.
- **2026-09-27**: An interface or abstract expected output is read into an implementation of the
  expected type the response names, matched among loaded types; the rule was "never a type the
  response names", which left such outputs unreadable.
- **2026-09-27**: Recorded, with the change it describes.
