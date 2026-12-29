# Trax.Api

The GraphQL layer: schema generation over `[TraxQueryModel]` entities, authentication and
authorization, subscriptions, persisted operations, audit, the cross-schema data
loaders, and the React operations dashboard a host serves over them (Trax.Api.Dashboard). It
sits above `Trax.Scheduler` and below `Trax.Samples`.

This file is the entry point. It routes; it does not restate the rules.

## Architecture decisions

`docs/adr/` records **why** things are the way they are. A documentation page says what the
rule is; an ADR says whether it is a deliberate constraint or an accident, so you can tell
which ones are safe to change. Read the relevant one before proposing to change a rule, and
if your work contradicts one, say so rather than silently overriding it.

| Working on | Read first |
| --- | --- |
| anything in an `AddTrax*` extension | [0002](./docs/adr/0002-reading-the-service-collection-is-order-dependent.md), before you read the `IServiceCollection` |
| a new host-configuration surface | [0001](./docs/adr/0001-a-misconfigured-host-fails-at-startup.md), it needs a startup validator |
| subscriptions or socket auth | both, in that order, then [0006](./docs/adr/0006-one-socket-interceptor-composes-every-token-scheme.md), which removed the ordering from subscription auth. This is where the silent failure happened |
| query models: navigations, filter or sort inputs, `BindFields`/`ExposeAs` | [0025](./docs/adr/0025-every-entity-a-query-model-reaches-declares-its-posture.md): every entity a model reaches declares its posture, and the inputs follow the exposed field set and the target's gate |
| a type extension, type module or `ConfigureSchema` field | [0003](./docs/adr/0003-a-type-extension-field-declares-its-own-posture.md), the field declares its own posture unless its parent's gate covers it |
| the HTTP transport (GET, preflight headers, `ModifyServerOptions`) | [0024](./docs/adr/0024-graphql-get-is-off-unless-the-host-opts-in.md), GET is off unless the host opts in |
| `onJunctionEvent` or `operations.junctionRuns` | [0037](./docs/adr/0037-a-runs-step-feed-follows-one-run-with-its-trains-visibility.md): a run's steps follow one run and carry its train's visibility, after 0011 and 0032 |
| `MaxOperationsPerRequest`, or a new namespace field | [0029](./docs/adr/0029-the-operation-cap-counts-the-operations-under-each-namespace.md): the cap counts the fields under each namespace, so a field that only groups others must be marked with `NamespaceField` |
| a new field under `operations`, or anything a pipeline, service or monitor calls | [0041](./docs/adr/0041-operations-holds-only-what-the-dashboard-does.md): every `operations` field is something the dashboard does, read from its documents by `OperationsIsAdminOnlyTests`; anything else gets its own root and gate, as persisted-operation management did |
| persisted-operation ids, their caches, or cross-node invalidation | [0026](./docs/adr/0026-a-persisted-operation-id-means-one-document-on-every-node.md): an id runs only the stored document, and a host declares a broadcaster or `SingleNode()`; then [0034](./docs/adr/0034-a-cached-persisted-operation-is-never-older-than-the-last-change-or-its-maximum-age.md): every cache entry carries a generation and a maximum age |
| the OIDC session cookie (`AddTraxOidcAuth`: its name, lifetime, saved tokens) | [0047](./docs/adr/0047-an-oidc-session-is-bounded-and-carries-no-tokens.md): `__Host-` prefixed, ends at an absolute lifetime, carries no provider tokens unless the host opts in |
| how a socket validates a JWT | [0022](./docs/adr/0022-a-socket-authenticates-through-the-schemes-handler.md): through the scheme's own handler, never a copy of its validation |
| the principal id, or anything keyed on it | [0023](./docs/adr/0023-a-principal-id-is-qualified-by-its-scheme.md): it is `{scheme}:{id}`, built only by `ToClaimsPrincipal` |
| the audit pipeline (`Trax.Api.GraphQL.Audit`) | [0027](./docs/adr/0027-an-audit-entry-records-no-value-the-caller-sent-unless-the-host-opts-in.md): no value the caller sent is recorded unless the host opts in, and [0035](./docs/adr/0035-a-refused-request-is-always-audited.md): the skip options drop only requests that succeeded |
| `requeueAllDeadLetters`, or an operations mutation that can outlast a request | [0036](./docs/adr/0036-requeue-all-runs-in-the-background-and-returns-a-handle.md): it runs as a background job and returns a handle; the fold never shares the request's lifetime |
| `startBulkOperation`, `bulkOperation(s)`, or the list filters in `ListFilters` | [0045](./docs/adr/0045-a-bulk-operation-applies-to-a-confirmed-snapshot-of-a-filter.md): it runs over a snapshot of the filter's ids whose count the caller confirmed, in batches of at most 500 through the shared operations; no cap, so it is measured in the stress suite |
| the `machines` root (`MachineTypeModule`, `MachineResolvers`, `MachineEventCountValidatorRule`) | central `docs/0048`: each machine a host exposes is its own typed API; every write dispatches the internal state-machine train through the mediator, one machine write per operation |
| `UseTraxApiDashboard`, or anything Trax.Api.Dashboard serves | [0039](./docs/adr/0039-the-api-dashboard-requires-an-authorization-posture.md): it refuses to start without a posture (`RequirePolicy`, `RequireRoles` or `AllowAnonymousShell()`). The React app is in `src/Trax.Api.Dashboard/ClientApp`, its own npm project; a build embeds it only when its `node_modules` is installed, and packing refuses an assembly without it |
| `queueTrain` or `requeueExecution` | central `docs/0017`, they enqueue through the mediator so per-train authorization applies; manifest triggers and dead-letter requeues pass the operations gate and then authorize the caller for the manifest's train the same way (background work carries a `TrainAuthorizationGrant`) |
| what `requeueExecution` replays | central `docs/0041`, the requeued run replays the decisions the execution recorded |
| `failureClass` on executions, or the `executions(failureClass:)` filter | central `docs/0020`, a failure is classified where it happens |
| `subjectKey` or `confirmedAt` on work queue reads | central `docs/0019` and `docs/0018` |

Decisions binding more than one folder live in the central corpus at `Trax.Docs/adr/`, whose
index lists them by folder. Among those that name `api`: executable guards, the
dependency direction, the three test conventions, the canonical train name being the
interface FullName, the documentation lints, feature-package tables shipping in the core
provider migration set, the public API baseline, test frameworks staying out of shipped
libraries, property tests using CsCheck in test projects only (`0044`), exemplars declared by attribute, Trax owning its vocabulary, tests owning their
timeouts, every `PackageVersion` naming a referenced package, a chain being a declaration
(`0016`), the enqueue, staging, subject and failure-classification decisions (`0017` to
`0020`), the shared dashboard/API operations (`0022`), a requeue replaying decisions (`0041`), and one
repository releasing at one version (`0042`). The index is at
[`../Trax.Docs/adr/README.md`](../Trax.Docs/adr/README.md).

## When your change makes a decision

Most changes do not. When one does (reversing it would cost something real, a future reader
would ask why it is like this, and there were real alternatives), it takes five steps and
the build enforces four. The root CI's `adr-guard` job checks this folder on every pull
request that changes it or a folder upstream of it.

| | Step | Enforced |
| --- | --- | --- |
| 1 | Notice you made a decision, and write the ADR | no, this is the human step |
| 2 | Tag it `areas`, and add it to `docs/adr/README.md` | yes |
| 3 | Say where it stands in `## Status` and record it in `## Changelog` | yes |
| 4 | Give it `## Exemplars`: guards, `**Enforced elsewhere:**`, or `**Unenforced:**` with a reason | yes |
| 5 | Have each guard you named cite the ADR back, in its docstring and its failure message | yes |

Step 1 is the only one you have to remember, because no test can detect a decision you chose
not to record. The format is
[`.claude/skills/recording-decisions/ADR-FORMAT.md`](../.claude/skills/recording-decisions/ADR-FORMAT.md).

## Guards and validators

`tests/Trax.Api.Tests.Meta/` holds the shared convention guards every .NET folder runs (the list is `SharedGuardsTests.Shared` in Trax.Core.Tests.Meta), and these:

- `WorkQueueCreationSitesTests` allows no site in this folder to build a work queue row
  (`docs/0017`). Trax.Scheduler runs its own copy with its own allow-list.
- `NoSilentRegistrationOrderDependenceTests` is the census behind
  [0002](./docs/adr/0002-reading-the-service-collection-is-order-dependent.md).
- `NoForeignAuthorizationAttributesTests` keeps HotChocolate's `[Authorize]` and `[AllowAnonymous]`
  out of Trax's own code (`docs/0013`). Trax.Samples runs it too.
- `NoHandBuiltClockOrLoweringTests` refuses a clock or a lowering built as an expression node by
  reflection, which the analyzer profile cannot see. Trax.Scheduler runs it too.
- `PublicApiSurfaceTests` keeps the published surface in a committed baseline (`docs/0010`).
- `InfrastructureRecordsADeployFactTests`, shared with Trax.Effect and Trax.Scheduler: a project
  that references a RabbitMQ, SQS, Lambda or Npgsql client records a `DeployFact` (`docs/0060`).
- `SchemaHardeningSitesTests` refuses a GraphQL schema started outside
  `GraphQLServiceExtensions.cs`, or started there without passing through
  `TraxSchemaHardening.Apply`.
- `HttpContextAssignmentSitesTests` refuses any assignment to `IHttpContextAccessor.HttpContext`
  outside `DetachedTrainRun.cs`: the holder is shared by every operation on a socket.
- `OutOfTrainTerminalWritesTests`, shared with Trax.Effect, Trax.Mediator and Trax.Scheduler:
  every Failed/Cancelled write outside a train is listed with the file that publishes it, and
  `FailureReason`/`StackTrace` is written outside `Metadata` only as a literal, a variable or an
  `AddException`-produced value. Both lists are empty here: run state changes go through
  Trax.Scheduler's `OperationsService`.
- `HostSuppliedServicesAreTryAddedTests`, shared with Trax.Effect, Trax.Mediator and Trax.Scheduler:
  a default for a service the host is documented to supply itself is registered with `TryAdd`, so a
  host's own registered first is kept; `AddTraxApi`'s replacement of the principal provider is the
  one listed overwrite.
- `ReplayCacheTwinsTests` keeps `InvalidationReplayCache` the same code as Trax.Effect's
  `BroadcastReplayCache`.
- `SignatureComparisonTests` requires every file in this folder or upstream that computes an HMAC
  to compare with `CryptographicOperations.FixedTimeEquals`.
- `NoParenthesisedPluralsTests` refuses a `run(s)`-style plural in the string literals of `src`
  and of the console's `ClientApp/src`; messages count with `Plural.Of` or `plural()`.

Runtime validators fail the host at startup rather than at request time: those under
`src/Trax.Api.GraphQL/Startup/` and `src/Trax.Api.GraphQL.PersistedOperations/Startup/`,
`TraxGraphQLAuthPolicyValidator` alongside the authorization code, and the environment checks in
the auth packages (`*EnvironmentValidator`, `TailscaleTrustValidator`). They derive from `StartupGate` and check in `StartingAsync`, after the
container is complete and before Kestrel or any worker starts (Api ADR 0001).
`QueryModelScalarCollectionIndexValidator` sits beside them and is advisory: it logs a
missing-index warning and never blocks startup.

The census is on: every guard class under that folder is either credited to an ADR or
carries `Not ADR-enforcing:` with a reason, and the `adr-guard` job checks it. A new guard is
unclassified until you choose, and the build says so. Opting out is a normal answer; a reason
that reads as a deferral is not.

## Running the tests

There is no compose file in this folder. Postgres and RabbitMQ come from Trax.Samples'
stack, which starts both with the `trax`/`trax123` credentials the fixtures expect
and creates the four databases they hard-code:

```bash
docker compose -f ../Trax.Samples/docker-compose.yml up -d
dotnet test
```

Those four databases (`trax_api_operations`, `trax_api_workqueue`, `trax_api_logs`,
`trax_api_health`) come from the compose file's init script, which Postgres runs only when
the container is first created. Against a container that predates them, or a Postgres started some
other way, there is no one-liner: bring up a `postgres:17` on 5432 and a
`rabbitmq:4-management` on 5672 with that user and password the way
`../.github/workflows/ci.yml` does, then create the databases the way its "Create test
databases" step does from the `databases` list in `../.github/ci/packages.json`.

```bash
for db in trax_api_operations trax_api_workqueue trax_api_logs trax_api_health; do
  PGPASSWORD=trax123 psql -h localhost -U trax -d trax -c "CREATE DATABASE $db;"
done
```

`OperationsQueriesTests`, `WorkQueueOperationsTests`, `LogQueriesTests` and
`TraxHealthServiceTests` name those databases and do not create them, so they fail rather
than skip when one is missing. The AuthE2E suite provisions its own through
`AuthE2EHost.EnsureDatabaseExists`, so adding a fixture there needs no setup change, and
the persisted-operations integration tests skip when Postgres or the broker is unreachable.
