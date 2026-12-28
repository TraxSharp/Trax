---
title: Turn on persisted operations
description: "Make a Trax GraphQL host run only stored documents: register persisted operations, roll out in shadow mode, upload documents, scale to several nodes."
type: how-to
area: api
nav_order: 5
source:
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations
---

# Turn on persisted operations

These steps take a Trax GraphQL host from accepting any query to running only documents stored
under an id. What the contract is and why the host asks how changes reach each node is in
[Persisted operations](/docs/api/persisted-operations). The
[Persisted Operations sample](/docs/samples/persisted-operations) is a working host.

## 1. Check the prerequisites

- The documents live in the `trax.persisted_operation` table, read and written through the Trax
  data context, so the host needs a data provider such as
  `AddEffects(effects => effects.UsePostgres(...))`. The tables come with the Trax schema
  migrations.
- Install the package:

```bash
dotnet add package Trax.Api.GraphQL.PersistedOperations
```

## 2. Register persisted operations

Start in shadow mode: inline queries still run, and each one is logged, so you can see which
clients would be refused before anyone is.

```csharp compile
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Mediator.Extensions;

builder.Services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UsePostgres(connectionString))
        .AddMediator(typeof(Program).Assembly)
);

builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .UsePersistedOperations(opts =>
            opts.RequirePersisted(false)
                .LogNonPersistedRequests(true)
                .SingleNode()
                .GateManagement(roles: "Deployer")
        )
);
```

- `SingleNode()` says one process serves the endpoint and writes the store. With more than one
  node, use step 6 instead. The host refuses to start with neither, or with both.
- `GateManagement` serves the management fields, `persistedOperations { ... }` at the root, to a
  role or policy. Without it they are not in the schema. It is a gate of its own: the uploader
  needs this role and nothing under `operations`, which `UsePersistedOperations` does not expose.
  The other choices are in [Authorization rules](/docs/security/authorization-rules).
- `RequirePersisted(false)` without `LogNonPersistedRequests(true)` does nothing, and the host
  refuses to start.

## 3. Register or upload the documents your clients send

### A frontend generated with `trax client`

A frontend whose client [`trax client`](/docs/reference/cli#frontend-clients-trax-client) generates
uploads nothing: the host registers its documents when it starts.

1. The frontend writes one `.graphql` document per operation it sends to a train, and
   `trax client --documents 'src/graphql/*.graphql'` writes them, with every fragment they spread,
   to `trax.documents.json` under its `--out`. Commit the file with the rest of the client.
2. Copy the file beside the host's build. A `None` item in the host's project does it on every
   build:

```xml
<ItemGroup>
  <None
    Include="..\web\src\trax\trax.documents.json"
    Link="trax.documents.json"
    CopyToOutputDirectory="PreserveNewest"
    Condition="Exists('..\web\src\trax\trax.documents.json')"
  />
</ItemGroup>
```

3. Name it in `ClientDocuments(path)`. A relative path resolves against the content root, so
   pass the build output's:

```csharp compile
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;

builder.Services.AddTraxGraphQL(graphql =>
    graphql.UsePersistedOperations(opts =>
        opts.RequirePersisted(true)
            .SingleNode()
            .ClientDocuments(Path.Combine(AppContext.BaseDirectory, "trax.documents.json"))
    )
);
```

The host checks every document when it starts, as `trax client` did, and refuses to start, naming
it, when the file is missing or malformed or a document no longer fits the schema. An export with
`--trax-export-client` does not read the file, so the first build may run without one. Each
document is stored under `trax_client_<name>_<hash of its text>`; a version a frontend no longer
holds keeps running until no node has registered it for the grace period. Deploy the host before
the frontend: a page sends ids the host registers only once it is built with the new file.
[Fetch only what a component needs](/docs/api/fetch-only-what-a-component-needs) covers writing the
documents.

The host registers its own documents the same way, so these ids are reserved and no upload may use
them (`RESERVED_ID`):

| Prefix | Registered for |
|---|---|
| `trax_client_` | a frontend's documents, from `ClientDocuments(path)` |
| `trax_machine_` | every exposed machine operation |
| `trax_progress_` | `runProgress`, when a train carries `[TraxRunProgress]` |
| `trax_view_` | each view a host serves from features |
| `trax_console_` | the operations console's own documents, when the host serves the console |
| `trax_train_` | nothing now: the train documents an earlier version generated |

What each holds is under
[Generated documents](/docs/sdk-reference/persisted-operations/use-persisted-operations#generated-documents).

### Any other client

Each client's build produces a manifest of ids and documents. Upload it before the clients that
use it ship, from CI or a deploy step. Over GraphQL, as a caller the management gate admits:

```graphql
mutation Upload($input: UploadPersistedOperationInput!) {
  persistedOperations {
    uploadPersistedOperation(input: $input) {
      success
      operation { id shapeFingerprint isActive }
      errors { code message }
    }
  }
}
```

```json
{ "input": { "id": "userProfile_v1", "document": "query UserProfile($id: Int!) { user(id: $id) { id name email } }" } }
```

Or in process, from a tool that registers only the store:

```csharp compile
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Api.GraphQL.PersistedOperations.GraphQL.Models;
using Trax.Api.GraphQL.PersistedOperations.Services;

builder.Services.AddPersistedOperationStore(store =>
    store.UseRabbitMqInvalidation(
        rabbitMqConnectionString,
        o => o.SigningKey = Convert.FromBase64String(configuration["Trax:InvalidationSigningKey"]!)
    )
);

var app = builder.Build();
var service = app.Services.GetRequiredService<IPersistedOperationsService>();

var result = await service.UploadAsync(
    new UploadPersistedOperationInput(
        "userProfile_v1",
        "query UserProfile($id: Int!) { user(id: $id) { id name email } }"
    ),
    CancellationToken.None
);

foreach (var error in result.Errors)
    Console.WriteLine($"{error.Code}: {error.Message}");
```

`UseRabbitMqInvalidation` here is the broker the GraphQL nodes use, with the signing key they share,
so they hear of the upload;
`store.SingleNode()` instead when no other process caches the operations. A refused upload comes
back as an error with a code, never as an exception; the codes are on
[Management mutations](/docs/sdk-reference/persisted-operations/management-mutations#error-payload).
An upload that would change the response shape of an existing id is refused with
`SHAPE_DIFF_VIOLATION`; pass `bypassShapeDiff: true` only once you have checked that shipped
clients still read the new shape.

## 4. Watch the logs, then enforce

Run in shadow mode for a full release cycle. Each inline query is logged at Information as
`Trax persisted-operations observed inline query`, with its operation name. When nothing
unexpected is left, turn enforcement on, first on a canary environment, then in production:

```csharp compile
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;

builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .UsePersistedOperations(opts =>
            opts.RequirePersisted(true).SingleNode().GateManagement(roles: "Deployer")
        )
);
```

An inline query is now refused with `PERSISTED_OPERATION_REQUIRED` and HTTP 400, introspection
included; add `.AllowIntrospection()` to let a schema reader through.

Most hosts want enforcement everywhere but Development, and a switch there for tests that send
documents as text. One call says that, and reads the `PersistedOperations:Require` setting in
Development only:

```csharp compile
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;

builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .UsePersistedOperations(opts =>
            opts.RequirePersistedOutsideDevelopment(builder.Environment, builder.Configuration)
                .SingleNode()
                .GateManagement(roles: "Deployer")
        )
);
```

## 5. Let developer tools run inline queries

In Development, name the operations a playground or smoke test may run inline:

```csharp compile
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;

builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .UsePersistedOperations(opts =>
        {
            opts.RequirePersisted(true).SingleNode().GateManagement(roles: "Deployer");
            if (builder.Environment.IsDevelopment())
                opts.AllowOperations("playground_smoke_test")
                    .AllowOperationsMatching(name => name.StartsWith("dev_"));
        })
);
```

The allowlist matches the name the caller sends, not the document. With `RequirePersisted(true)`
a host that declares one starts only in Development, so keep the `IsDevelopment()` check; see [Allowlist and dev carve-outs](/docs/api/persisted-operations#allowlist-and-dev-carve-outs).

## 6. Run more than one node

When more than one node serves the endpoint, or anything else writes the store, broadcast each
change over RabbitMQ so every node empties its caches:

```csharp compile
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;

builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .UsePersistedOperations(opts =>
            opts.RequirePersisted(true)
                .UseRabbitMqInvalidation(
                    rabbitMqConnectionString,
                    o => o.SigningKey = Convert.FromBase64String(configuration["Trax:InvalidationSigningKey"]!)
                )
                .WithCacheMaxAge(TimeSpan.FromMinutes(2))
                .GateManagement(roles: "Deployer")
        )
);
```

- Every node and uploader signs each change with the same key, at least 32 bytes
  (`openssl rand -base64 32`), and a node drops a message not signed with it. Without a key the host
  refuses to start, and so it does for plain `amqp://` to a broker that is not on this machine; see
  [PersistedOperationsBuilder](/docs/sdk-reference/persisted-operations/persisted-operations-builder#signing-and-transport).
- `WithCacheMaxAge` bounds how long a node serves a change it missed. The default is five minutes.
- When a mutation returns `CHANGE_NOT_BROADCAST`, the change is saved and in force on the node that
  made it, and the broker did not confirm the broadcast. Repeat the change to send it again.
- `WithInMemoryCache()` adds a cache of the store's lookups (`IPersistedOperationCache`; a change
  on this node, or one heard from the broker, calls its `Invalidate` for that id). Add it only when
  measurements show the lookup is hot; its TTL may not exceed the maximum age.

Every builder method is on
[PersistedOperationsBuilder](/docs/sdk-reference/persisted-operations/persisted-operations-builder).

## 7. Manage operations from the operations console

With the [operations console](/docs/dashboard) on the host, a **Persisted operations** entry appears
under **API admin** once the host turns on persisted operations with `UsePersistedOperations(...)`
and declares the management gate with `GateManagement(...)`, and the caller passes that gate.
Without them the entry is hidden, and `/trax/dashboard/api-admin/persisted-operations` says
management is not served on this server.

The page reads and writes through the `persistedOperations` fields, so every request it sends is
held to the management gate, whoever loaded the page. An operator who manages documents needs a
credential the gate admits, besides one for the `operations` gate the rest of the console uses.

The page lists `trax.persisted_operation` a page at a time, filters by tenant, status and id
prefix, and uploads, edits, deactivates and restores against the row's own tenant. It goes through
the same service as any other caller of those fields, so it refuses what the API refuses, with the
same message; parse, schema and shape errors show inline in the editor, and its bypass checkbox is
the `bypassShapeDiff` flag. A change saved but not broadcast shows as a warning carrying the
`CHANGE_NOT_BROADCAST` message, not as a refusal.

The console keeps working on a host that requires persisted operations: the host registers the
console's own documents when it starts and the console sends them by id. The persisted-operation
pages still send text, which runs behind `GateManagement`. See
[UseTraxApiDashboard](/docs/sdk-reference/api-dashboard/use-trax-api-dashboard#with-persisted-operations).
The console's own setup, including the posture it refuses to start without, is in
[Add the console to a host](/docs/dashboard/add-the-console-to-a-host).

## SDK Reference

> [UsePersistedOperations](/docs/sdk-reference/persisted-operations/use-persisted-operations) | [PersistedOperationsBuilder](/docs/sdk-reference/persisted-operations/persisted-operations-builder) | [IPersistedOperationsService](/docs/sdk-reference/persisted-operations/i-persisted-operations-service) | [IPersistedOperationStore](/docs/sdk-reference/persisted-operations/i-persisted-operation-store) | [Management mutations](/docs/sdk-reference/persisted-operations/management-mutations) | [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql)
