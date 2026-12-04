---
title: Call another GraphQL server
description: "Call a GraphQL server from .NET with Trax.Client: generate typed documents from its schema file, send them, follow subscriptions, and keep them checked in CI."
type: how-to
area: api
nav_order: 1
source:
  - Trax.StateMachine/dotnet/src/Trax.Client
redirect_from:
  - /docs/api-graphql-client
---

# Call another GraphQL server

[Trax.Client](/docs/sdk-reference/client-api/dotnet-client) is the .NET client for any GraphQL schema, a Trax host's
or a server someone else owns. You write each operation as a `.graphql` document against the server's schema file,
`trax client` generates a typed client from them, checking every document against the schema, and the client sends
queries and mutations over HTTP and follows subscriptions over graphql-transport-ws. Every answer is a value (data,
the server's errors, or a transport failure), so a refusal never throws. It needs no trains, mediator or database.

> **Obsolete.** This page used to teach `Trax.Api.GraphQL.Client`'s `AddTraxGraphQLClient` and
> `IGraphQLClientExecutor`. Both are obsolete, with `AddKeyedTraxGraphQLClient` and `GraphQLClientExecutor`, and are
> removed at the next major; naming one raises warning CS0618. Their reference stays under
> [GraphQL Client](/docs/sdk-reference/graphql-client) until then.

## 1. Install the package and the tool

```bash
dotnet add package Trax.Client
dotnet tool install --global Trax.Cli
```

## 2. Check in the schema and write the documents

Save the server's schema as SDL in your repository, for example `Schemas/players.graphql`, and write each operation
in a file of its own:

```graphql
# ops/GetPlayer.graphql
query GetPlayer($id: String!) {
  player(id: $id) { id name level }
}
```

A document holds one named operation; fragments may sit beside it.

## 3. Generate the client

```bash
trax client --schema Schemas/players.graphql --documents 'ops/*.graphql' --out Players
```

Each document is checked against the schema first, and every refusal is reported at once, so a query the server
cannot answer fails here rather than in production. Under `--out` it writes `PlayersDocuments`, with a
`TraxDocument<TVariables, TResult>` per document, the variables and result records each selects, and
`IPlayersClient` with `PlayersClient`, a method per document. What each file holds is in
[A schema the app does not host](/docs/reference/cli#a-schema-the-app-does-not-host). Commit the generated files.

## 4. Build the client

A `TraxClient` sends through a transport that names the endpoint. Its `HttpClient` must not follow redirects, which
could carry a request somewhere you never named:

```csharp compile=client
using Trax.Client;

builder.Services.AddSingleton(_ => new TraxClient(
    new TraxHttpTransport(
        new TraxHttpTransportOptions
        {
            Http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }),
            Endpoint = new Uri("https://players.example.com/graphql"),
        })));
```

An `http` endpoint is refused unless its host is loopback or `AllowInsecureTransport` is set.

## 5. Send a document

The generated client wraps the `TraxClient`:

```csharp fragment
IPlayersClient players = new PlayersClient(traxClient);
var answer = await players.GetPlayerAsync(new() { Id = "player-1" }, cancellationToken);
```

Without the generated wrapper, send a document yourself. This is the shape `trax client` writes, by hand:

```csharp compile=client
using System.Text.Json.Serialization;
using Trax.Client;

public sealed record GetPlayerVariables
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }
}

public sealed record GetPlayerResult(PlayerProfile? Player);

public sealed record PlayerProfile(string Id, string Name, int Level);

public static class PlayersDocuments
{
    public static readonly TraxDocument<GetPlayerVariables, GetPlayerResult> GetPlayer = new(
        "GetPlayer",
        TraxOperationKind.Query,
        Id: null,
        "query GetPlayer($id: String!) { player(id: $id) { id name level } }");
}

public sealed class PlayerLookup(TraxClient players, ILogger<PlayerLookup> logger)
{
    public async Task<PlayerProfile?> Find(string id, CancellationToken cancellationToken)
    {
        var answer = await players.SendAsync(
            PlayersDocuments.GetPlayer, new GetPlayerVariables { Id = id }, cancellationToken);
        if (!answer.Succeeded)
            logger.LogWarning("Players refused GetPlayer ({Code}): {Message}", answer.Code, answer.Message);
        return answer.Data?.Player;
    }
}
```

`Errors` holds what the server refused, `Failure` a transport failure (no answer, a status with no GraphQL body, data
that does not fit `TResult`), and `Succeeded` is true only with data and neither. `SendAsync` throws only when the
token is cancelled, or before anything is sent for a subscription document.

## 6. Add authentication and timeouts

Put your own `DelegatingHandler` in front of the handler, and set the timeout on the `HttpClient`:

```csharp compile
using Trax.Client;

var http = new HttpClient(
    new BearerTokenHandler { InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false } })
{
    Timeout = TimeSpan.FromSeconds(30),
};
var players = new TraxClient(new TraxHttpTransport(
    new TraxHttpTransportOptions { Http = http, Endpoint = new Uri("https://players.example.com/graphql") }));
```

`BearerTokenHandler` stands for your own handler. The transport finds the `SocketsHttpHandler` behind it and checks
that it follows no redirects. A handler it cannot inspect (an `IHttpClientFactory` client, a test server's) is
refused unless `HandlerFollowsNoRedirects` says it follows none. Nothing is retried: a mutation is not safe to repeat.

## 7. Call several servers

A client is one server. Register one per server, keyed if they share a container:

```csharp compile
using Trax.Client;

builder.Services.AddKeyedSingleton("billing", (_, _) => ClientFor("https://billing.example.com/graphql"));
builder.Services.AddKeyedSingleton("shipping", (_, _) => ClientFor("https://shipping.example.com/graphql"));

static TraxClient ClientFor(string endpoint) =>
    new(new TraxHttpTransport(new TraxHttpTransportOptions
    {
        Http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }),
        Endpoint = new Uri(endpoint),
    }));
```

Generate each server's client from its own schema file, with its own `--out`. A document sent to the wrong server is
refused by that server, as an answer whose `Errors` say so.

## 8. Follow a subscription

Subscriptions go over one graphql-transport-ws socket, given to the transport:

```csharp fragment
var socket = new GraphQLSubscriptionSocket(new GraphQLSubscriptionSocketOptions
{
    Endpoint = new Uri("wss://players.example.com/graphql"),
});
var client = new TraxClient(
    new TraxHttpTransport(new TraxHttpTransportOptions { Http = http, Endpoint = endpoint, Socket = socket }),
    new TraxClientOptions { MaxResubscribeAttempts = 5 });

await foreach (var change in new PlayersClient(client).PlayerChangedAsync(new() { Id = id }, stopping))
{
    if (change is TraxStreamEvent<PlayerChangedResult>.Ended { Reason: TraxStreamEndReason.Refused or TraxStreamEndReason.Lost })
        await ReadPlayerAgainAsync();
}
```

A dropped stream is subscribed again with backoff. It ends `Refused` when the server refuses it, and `Lost` when it
could not be subscribed again within `MaxResubscribeAttempts` tries; after either, read the state again. See
[.NET client](/docs/sdk-reference/client-api/dotnet-client).

## 9. Keep the documents checked

Run the generator with `--check` in CI. It writes nothing and fails when the committed client is not what the schema
and the documents generate:

```bash
trax client --schema Schemas/players.graphql --documents 'ops/*.graphql' --out Players --check
```

The check proves the documents match the schema file. Refresh the file whenever the server's schema changes, for
example in a scheduled job that fetches it from a non-production server and fails on a difference.

## 10. Point the client at a test server

In an end-to-end test, send through the `HttpClient` a `WebApplicationFactory` creates, with redirects off:

```csharp fragment
var http = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
var client = new TraxClient(new TraxHttpTransport(new TraxHttpTransportOptions
{
    Http = http,
    Endpoint = new Uri("http://localhost/trax/graphql"),
    HandlerFollowsNoRedirects = true,
}));
```

The [GraphQL Client sample](/docs/samples/graphql-client) does this in its E2E suite, against two Trax servers with a
client each.

## SDK Reference

> [TraxClient](/docs/sdk-reference/client-api/dotnet-client) | [trax client](/docs/reference/cli#a-schema-the-app-does-not-host)
