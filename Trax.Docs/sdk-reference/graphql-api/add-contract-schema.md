---
title: AddContractSchema
description: "Reference for AddContractSchema: serve a GraphQL schema file someone else wrote, each root field answered by a train, with the trax schema's protections."
type: reference
area: api
surface: graphql
package: Trax.Api.GraphQL
namespace: Trax.Api.GraphQL.Contracts
parent: GraphQL API
grand_parent: SDK Reference
nav_order: 15
source:
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/TraxGraphQLBuilder/TraxGraphQLBuilder.ContractSchemas.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/ContractSchemaBuilder.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/ContractFieldBuilder.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/ContractTopicEvent.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/IContractIdempotencyStore.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/ContractSchemaPlan.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/ContractTypeFit.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/WrappedDescriptions.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/ContractResolvers.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/ContractSubscriptions.cs
  - Trax.Api/src/Trax.Api.GraphQL/Contracts/DetachedTrainRun.cs
  - Trax.Api/src/Trax.Api.GraphQL/Hardening/TraxSchemaHardening.cs
---

# AddContractSchema

Serves a GraphQL schema file that another party wrote and owns, at its own path beside the `trax` schema. The file is
served as written; each of its root fields is answered by one train. The how-to is
[Serve a schema someone else owns](/docs/api/serve-a-schema-someone-else-owns).

## Signature

```csharp fragment
public TraxGraphQLBuilder AddContractSchema(
    string name,
    Func<ContractSchemaBuilder, ContractSchemaBuilder> configure);
```

```csharp fragment
services.AddTraxGraphQL(graphql => graphql
    .AddContractSchema("tracker", contract => contract
        .FromFile("contracts/tracker.graphql")
        .At("/tracker/graphql")
        .Field("Query.server", f => f.Train<IServerTrain>())
        .Field("Query.item", f => f.Train<IItemTrain>())
        .Field("Mutation.fileWork", f => f.Train<IFileWorkTrain>().Idempotent("input.idempotencyKey"))
        .Field("Subscription.sessionChanged", f => f
            .Topic<ISessionTopicTrain>()
            .AnswerWith<ISessionTrain>())));

app.UseTraxGraphQL(); // maps /tracker/graphql, and /trax/graphql when the host has anything for it
```

`name` is unique in the host and is not `trax`. `UseTraxGraphQL` maps every contract schema at its path.
A host whose `AddTraxGraphQL` has contract schemas and nothing for the `trax` schema (no `[TraxQuery]`, `[TraxMutation]`
or `[TraxBroadcast]` train, served machine, view, query model, operations namespace, type module or `ConfigureSchema` callback) builds no `trax`
schema and maps no `/trax/graphql`; its contracts are served with every protection as before. A host with a mutation,
broadcast, view, type module or `ConfigureSchema` callback for the `trax` schema and no query is refused, rather than
have it silently not applied.
The [deploy export](/docs/sdk-reference/configuration/deploy-manifest) reports each contract's name and path in
`Endpoints.Contracts`, and the `api` role, whether or not the host serves the `trax` schema.

## What the file may hold

Object, input and enum types, the built-in scalars (`String`, `ID`, `Int`, `Float`, `Boolean`), lists, non-null types,
descriptions and a `schema { query mutation subscription }` definition. An interface, union, custom scalar or
extension is refused at startup. A field with arguments is allowed on a root type only: the train reads them.

A description in `"..."` that runs over several lines, which the GraphQL specification does not allow, is read as the
`"""..."""` block string it means: its lines keep their text, and the indentation they share is dropped. Reading it
moves nothing after it, so a parse error further down names its line and column in the file. A document the
specification allows is read unchanged.

The served schema has the file's types, fields, arguments, nullability and descriptions and no type the file lacks. The
one addition is the cost analyzer's `@cost` annotation, which enforces the cost limit and changes no field.

## Startup checks

The host is refused before it serves anything, with every problem named at once, when:

- a root field has no train, or a mapping names a field the file does not declare;
- a train is not registered with the mediator;
- a train has neither `[TraxAuthorize]` nor `[TraxAllowAnonymous]` on a contract with no `RequireAuthorization`, has
  both, or has `[TraxAllowAnonymous]` on a contract whose `RequireAuthorization` gates the endpoint;
- a train's input does not fit its field: each argument needs a settable property of the same name (camelCase, or
  `[JsonPropertyName]`), each property an argument, and an argument that may be null a nullable property;
- a train's output does not fit its field: each field of the schema's type needs a member of the same name, whose value
  cannot be null where the field is non-null, recursively through objects and lists;
- an enum's values and the C# enum's members differ (`PullRequest` is served as `PULL_REQUEST`);
- an idempotency key is not a non-null `ID` or `String` argument of a mutation, or is reached through an argument or
  input field that may be null (`input: FileWorkInput` rather than `input: FileWorkInput!`);
- an idempotent field's train is `[TraxAllowAnonymous]`: an answer is kept per caller's principal id, which a caller
  who is not signed in does not have.

`UseTraxGraphQL` refuses a contract whose `At` path is the trax schema's route prefix or the operations console's
path, compared trimmed, without a trailing slash and in any case, rather than leave routing to find the two ambiguous
on the first request. `UseTraxApiDashboard` makes the same check when it maps the console after the contracts.

A field whose only argument is `input`, an input object, takes that object as the train's input; any other field takes
a record with one property per argument.

## ContractSchemaBuilder

| Method | Does |
|---|---|
| `FromFile(string path)` | Reads the file, relative to the application's base directory. Copy it to the output. |
| `FromEmbeddedResource(Assembly assembly, string resourceName)` | Reads the file from an embedded resource. |
| `FromString(string sdl)` | Takes the document as text. |
| `At(string path)` | The path the schema is served at, starting with `/`, such as `/tracker/graphql`. Required. |
| `Field(string coordinate, Func<ContractFieldBuilder, ContractFieldBuilder> configure)` | Maps a root field, `Query.item`, `Mutation.fileWork` or `Subscription.sessionChanged`, to its trains. |
| `RequireAuthorization(string? policy = null)` | Gates the whole contract endpoint, on every transport, with the policy (or any signed-in caller). The `trax` schema's `RequireAuthorization` does not apply here. |
| `MaxExecutionDepth(int depth)` | A depth limit for this schema alone. |
| `MaxOperationsPerRequest(int maxOperations)` | An operation cap for this schema alone. |
| `AllowIntrospection(Predicate<HttpContext> predicate)` | The introspection decision for this schema alone. |
| `AllowInlineOperations()` | Runs inline documents on this schema when the host requires persisted operations. The `trax` schema and every other contract keep the rule; this schema keeps every other protection. The startup report names each contract that calls it. |

Every other protection, and these when not set, come from the `AddTraxGraphQL` builder.
[AddAudit](/docs/sdk-reference/api-audit/add-audit) on that builder audits the contract's requests too, each entry
naming the contract under `schema` in its metadata.

## ContractFieldBuilder

| Method | Does |
|---|---|
| `Train<TTrain>()` | The train that answers a query or mutation field. Its run goes through the mediator, so its rules apply and the run is recorded with its caller. |
| `Idempotent(string argumentPath)` | Makes a mutation idempotent on the argument at the path, such as `input.idempotencyKey`. The first call with a key runs the train; a repeat by the same caller with the same key answers the first answer and runs nothing. A failed run is not kept. The caller is their principal id: the train may not be `[TraxAllowAnonymous]`, and a call from a caller with no principal id runs the train with no answer kept or read. |
| `Topic<TTopicTrain>()` | A subscription's topic train. It takes the field's arguments and answers the topic name, a `string`. It runs as the caller on subscribe, so its rules decide who may follow, and again at every connection re-check. |
| `AnswerWith<TTrain>()` | A subscription's answering train, run for each subscriber on each event. It takes the arguments it names and answers the field's type. |

## ContractTopicEvent

```csharp fragment
public sealed record ContractTopicEvent(string? Note = null);
```

A host tells a subscription's followers that something changed by sending one to the topic its topic train names:

```csharp fragment
await sender.SendAsync("tracker.session." + id, new ContractTopicEvent("joined"), ct);
```

`sender` is HotChocolate's `ITopicEventSender`. The event carries no data and its `Note` is never sent: each
subscriber's answering train reads the answer afresh, with that subscriber's rights.

## IContractIdempotencyStore

```csharp fragment
public interface IContractIdempotencyStore
{
    ValueTask<JsonElement> AnswerOnceAsync(
        string key,
        Func<CancellationToken, Task<JsonElement>> run,
        CancellationToken ct);
}
```

Where an idempotent mutation's answers are kept. `AnswerOnceAsync` runs `run` once per `key` and answers its result to
every later call with that key; a run that throws is forgotten, so the key can be tried again. `run` does not depend
on the request that started it: it runs as that caller in a service scope of its own, so a caller who goes away
mid-run leaves the run going, and a retry with the key is answered by it. The key joins the
caller, the schema, the field and the key the caller sent, in that order, joined by `U+001F`. The default keeps
answers in memory for 24 hours, which holds on one node and is lost on restart; register your own before
`AddTraxGraphQL` for more. It keeps at most 1,000 answers per caller and 100,000 in all, which
[`MaxIdempotentAnswers`](/docs/sdk-reference/graphql-api/add-trax-graphql#builder-methods) changes. A new key past
either limit runs nothing and is refused with `TRAX_IDEMPOTENCY_LIMIT`; no kept answer is dropped to make room, since
its key would then run the train again. A repeated key is still answered.

## Errors

| Code | When |
|---|---|
| `UNAUTHENTICATED` | A caller who is not signed in is refused, by a train's rules or the contract's endpoint policy. Sign in and send again. |
| `TRAX_AUTHORIZATION` | A signed-in caller is refused, or a subscription's re-check no longer admits its subscriber; the stream ends. |
| `TRAX_INVALID_INPUT` | The arguments do not read as the train's input. |
| `TRAX_TRAIN_ERROR` | The train failed, or a topic train answered no topic. |
| `TRAX_IDEMPOTENCY_LIMIT` | An idempotent mutation sent a new key while the default store keeps as many answers as it may, for the caller or in all; `extensions.limit` is the limit reached. Nothing ran. Send again once an answer expires. |

## See also

- [Serve a schema someone else owns](/docs/api/serve-a-schema-someone-else-owns)
- [Secure a GraphQL host](/docs/security/secure-a-graphql-host)
- [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql)
