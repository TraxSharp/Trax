---
title: Serve a schema someone else owns
description: "Serve a GraphQL schema file another app wrote, each field answered by a train, under every protection the trax schema has, and call it from .NET."
type: how-to
area: api
nav_order: 13
source:
  - Trax.Api/src/Trax.Api.GraphQL/Contracts
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/TraxGraphQLBuilder/TraxGraphQLBuilder.ContractSchemas.cs
  - Trax.Api/src/Trax.Api.GraphQL/Hardening/TraxSchemaHardening.cs
  - Trax.Samples/samples/ContractSchema
---

# Serve a schema someone else owns

Some apps publish the GraphQL schema a server must serve for them: Ollo's `ollo-context.graphql` is one. The app owns
the file, so the server cannot rename a field or add a type; it can only answer it. `AddContractSchema` serves such a
file as written, at its own path beside `/trax/graphql`, with each root field answered by one of your trains and every
protection the `trax` schema has. This page uses a schema a "Tracker" app owns, served by a "Widgets" host; the whole
host is the [contract schema sample](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples/samples/ContractSchema).

## 1. Put the file in the host

Copy the file into the project unchanged, and copy it to the output:

```xml
<ItemGroup>
  <None Include="contracts/tracker.graphql" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

Keep it as the owner publishes it. When they change it, replace the file; startup tells you what no longer fits.

## 2. Write a train for each root field

Each query and mutation field is answered by one train. A field whose only argument is `input`, an input object, takes
that object as its input; any other field takes a record with a property per argument. The train's output has a member
for each field of the schema's type, with the same name in camelCase:

```graphql
type Query {
  item(owner: String!, repo: String!, number: Int!): Item
}

type Item {
  kind: ItemKind!
  title: String!
  notes: [Note!]!
}
```

```csharp fragment
public sealed record ItemQuery
{
    public required string Owner { get; init; }
    public required string Repo { get; init; }
    public required int Number { get; init; }
}

public sealed record ItemAnswer(ItemKind Kind, string Title, IReadOnlyList<Note> Notes);

public enum ItemKind { Issue, PullRequest } // served as ISSUE and PULL_REQUEST

[TraxAuthorize]
public sealed class ItemTrain : ServiceTrain<ItemQuery, ItemAnswer?>, IItemTrain { /* ... */ }
```

Every train says who may run it: `[TraxAuthorize]` (with a policy or roles) or `[TraxAllowAnonymous]` for a field
anyone may read, such as a discovery field.

`trax generate --schema tracker.graphql --output ./Widgets --name Acme.Widgets --contract` writes these trains, a
record per type and the registration below from the file, subscriptions included, and records the file's hash. A field
the schema lets answer null gets a train whose output may be null. The file is served at its name without the extension, in
kebab case, `/tracker/graphql` here; add `--path /widgets/graphql` when the owner's clients call another path. Run the same
command with `--check` in place of `--contract` when the owner publishes a new file: it fails, naming each field, once
a field has no train. The [CLI reference](/docs/reference/cli#a-contract-schema) has the details.

## 3. Map the fields

```csharp fragment
builder.Services.AddTraxGraphQL(graphql => graphql
    .AddContractSchema("tracker", contract => contract
        .FromFile("contracts/tracker.graphql")
        .At("/tracker/graphql")
        .Field("Query.server", f => f.Train<IServerTrain>())
        .Field("Query.item", f => f.Train<IItemTrain>())
        .Field("Query.session", f => f.Train<ISessionTrain>())
        .Field("Mutation.fileWork", f => f.Train<IFileWorkTrain>().Idempotent("input.idempotencyKey"))
        .Field("Subscription.sessionChanged", f => f
            .Topic<ISessionTopicTrain>()
            .AnswerWith<ISessionTrain>())));

var app = builder.Build();
app.UseTraxGraphQL(); // maps /tracker/graphql, and /trax/graphql when the host has anything for it
```

The host does not start until the file and the trains agree. A field with no train, a non-null field the train's
answer can leave null, an argument the train never reads, or a train with no `[TraxAuthorize]` or
`[TraxAllowAnonymous]` stops it, and the message names each one. Every check is on
[AddContractSchema](/docs/sdk-reference/graphql-api/add-contract-schema#startup-checks).

`Idempotent("input.idempotencyKey")` runs the train once per caller and key: a client that retries a mutation after a
dropped response gets the first answer, and nothing is filed twice. The caller is their principal id, so the train
must require sign-in: one marked `[TraxAllowAnonymous]` refuses the host, and a signed-in caller with no principal id
has each call run, with no answer kept.

## 4. Push changes to subscribers

A subscription field has two trains. The topic train takes the field's arguments and answers the name of the topic to
follow; it runs as the caller, so its rules decide who may subscribe. Refuse there, by its `[TraxAuthorize]` rule or by
failing, and the subscriber is refused:

```csharp fragment
public sealed class SessionTopicJunction(SessionBoard board, ICurrentPrincipalProvider caller)
    : Junction<SessionTopic, string>
{
    public override Task<string> Run(SessionTopic input) =>
        board.HasJoined(input.Id, caller.GetCurrentPrincipalId())
            ? Task.FromResult("tracker.session." + input.Id)
            : throw new TrainException("Join the session first.");
}
```

When something changes, send a `ContractTopicEvent` to the topic:

```csharp fragment
await sender.SendAsync("tracker.session." + id, new ContractTopicEvent(), ct);
```

Each subscriber's answering train then reads the session afresh, for that subscriber. While the stream runs, the topic
train runs again at each connection re-check (every 5 minutes, or `RecheckConnectionCredentialsEvery`); once it
refuses, the stream ends with `TRAX_AUTHORIZATION`, as a `trax` schema subscription does.

## 5. Decide who may call it

The contract gets the protections set on the `AddTraxGraphQL` builder: depth and cost limits, operation caps, the
introspection decision, POST only, socket origins, socket authentication with its re-check, persisted operations,
and [audit](/docs/sdk-reference/api-audit/add-audit): each request is an entry like a `trax` schema request's, with
the contract's name under `schema` in its metadata.
The endpoint policy is its own: `RequireAuthorization` on `AddTraxGraphQL` gates `/trax/graphql` only, because a
contract often has a field anyone may read. Gate the whole contract on its builder:

```csharp fragment
.AddContractSchema("tracker", contract => contract
    .FromFile("contracts/tracker.graphql")
    .At("/tracker/graphql")
    .RequireAuthorization("Members")
    /* fields */)
```

A client generated with `trax client --schema` sends its documents as text, since it belongs to the contract's owner
and has no ids registered with your host. If the host requires persisted operations, let this contract take inline
documents; `/trax/graphql` and every other contract still require persisted ones:

```csharp fragment
.AddContractSchema("tracker", contract => contract
    .FromFile("contracts/tracker.graphql")
    .At("/tracker/graphql")
    .AllowInlineOperations()
    /* fields */)
```

The depth and cost limits, the operation cap, the introspection decision and authorization still apply to it, and
the startup log names each contract that takes inline documents.

A caller who is not signed in is refused with `UNAUTHENTICATED`, which the owner's client reads as "sign in again".
A signed-in caller who may not is refused with `TRAX_AUTHORIZATION`.

A client may send its token on the socket as it does on HTTP, `{ "authorization": "Bearer eyJ…" }` in
`connection_init`, besides `authToken`, `apiKey` and `bearer`; see
[Subscriptions](/docs/sdk-reference/graphql-api/subscriptions#authentication).

A file whose owner wrapped a description over several lines in `"…"`, which the GraphQL specification does not allow,
is still served: Trax reads it as the block string it means. Every other part of the file must be GraphQL as written.

A host that has nothing of its own for `/trax/graphql` (no `[TraxQuery]`, `[TraxMutation]` or `[TraxBroadcast]` train,
no served machine, view or query model, no operations namespace and no type module or `ConfigureSchema` callback of
its own) builds no `trax` schema:
`UseTraxGraphQL` maps only the contracts, and `/trax/graphql` answers 404. Mark a train `[TraxQuery]` and the host
serves both.

Either way, the host's [deploy export](/docs/sdk-reference/configuration/deploy-manifest) names each contract and its
path under `endpoints.contracts`, and the `api` role, so `trax deploy` gives a host that serves only contracts a port,
a Service and one copy, as it does a host that serves `/trax/graphql`.

## 6. Call it from .NET

`trax client --schema tracker.graphql --documents "ops/*.graphql" --target dotnet --out Tracker` writes a
`TraxDocument` per operation and a typed client, `TrackerClient`, over
[Trax.Client](/docs/sdk-reference/client-api/dotnet-client). A subscription
returns `IAsyncEnumerable<TraxStreamEvent<T>>`, whose last event says why it ended. When the socket is refused or
lost, read the data again instead:

```csharp fragment
await foreach (var e in tracker.SessionChangedAsync(new() { Id = "s1" }, ct))
{
    switch (e)
    {
        case TraxStreamEvent<SessionChangedResult>.Next next:
            Show(next.Data);
            break;
        case TraxStreamEvent<SessionChangedResult>.Ended { Reason: TraxStreamEndReason.Refused or TraxStreamEndReason.Lost }:
            Show(await tracker.SessionAsync(new() { Id = "s1" }, ct));
            break;
    }
}
```

## See also

- [AddContractSchema](/docs/sdk-reference/graphql-api/add-contract-schema)
- [Secure a GraphQL host](/docs/security/secure-a-graphql-host)
- [The .NET client](/docs/sdk-reference/client-api/dotnet-client)
- [The `trax` CLI](/docs/reference/cli#a-contract-schema)

## SDK Reference

> [AddContractSchema](/docs/sdk-reference/graphql-api/add-contract-schema) | [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql) | [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize) | [The .NET client](/docs/sdk-reference/client-api/dotnet-client)
