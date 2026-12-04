---
title: GraphQL Client
description: "The GraphQLClient sample: two Trax servers and a plain HotChocolate server called from .NET through Trax.Client, one client per server, every answer a value."
type: explanation
area: samples
nav_order: 7
---

# GraphQL Client

`samples/GraphQLClient` in [Trax.Samples](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples) calls GraphQL
servers from .NET code with [Trax.Client](/docs/sdk-reference/client-api/dotnet-client), the .NET client for any
schema. Each document is typed by its variables and its data, and every answer is a value: data, the server's errors,
or a transport failure. Everything runs in memory: no database, no broker.

The documents are written out by hand so the sample reads on its own. In an app,
`trax client --schema <server>.graphql --documents 'ops/*.graphql' --target dotnet` generates them from the server's
schema file, checking each against it; see [Call another GraphQL server](/docs/api/call-another-graphql-server).

## What it proves

| Feature | Where |
|---|---|
| One consumer, two Trax servers with different schemas, a `TraxClient` for each | `Gateway/Program.cs`, `ServerClientsE2ETests` |
| A document written for one server refused by the other, as a GraphQL error in the answer rather than a throw | `ServerClientsE2ETests` |
| Documents reaching a Trax namespace through `discover { <namespace> { ... } }` | `Gateway/Documents/GatewayDocuments.cs` |
| A schema Trax does not own (a plain HotChocolate server), read through its root field and through an envelope, and written to with a mutation | `Trax.Samples.GraphQLClient/Program.cs`, `PlayerClientE2ETests` |

## Run

From the `Trax.Samples` root:

```bash
dotnet run --project samples/GraphQLClient/Trax.Samples.GraphQLClient.Gateway
dotnet run --project samples/GraphQLClient/Trax.Samples.GraphQLClient
```

The inventory and billing servers can also run on their own in Development
(`dotnet run --project samples/GraphQLClient/Trax.Samples.GraphQLClient.BillingServer`), the inventory
server on 5313 and the billing server on 5314, serving GraphQL at `/trax/graphql` and health at
`/trax/health`.

## Try it

The Gateway starts both servers on ports 5310 and 5311 and prints:

```text
serverB (inventory) -> Mechanical Keyboard, 42 on hand
serverC (billing)   -> invoice INV-1: 4999c (Paid)
serverB refused a billing query (schema isolation holds)
```

The player sample serves its HotChocolate server on 5312, reads player-1 twice, renames player-2, and ends with:

```text
  player == discover path : True
```

It exits with code 1 when the two reads disagree.

## How it works

### Layout

```
samples/GraphQLClient/
├── Trax.Samples.GraphQLClient.InventoryServer/   Trax server: discover { inventory { getProduct } }
├── Trax.Samples.GraphQLClient.BillingServer/     Trax server: discover { billing { getInvoice } }
├── Trax.Samples.GraphQLClient.Gateway/           starts both, calls each through its own TraxClient
└── Trax.Samples.GraphQLClient/                   a HotChocolate server and a TraxClient calling it
```

### The servers are ordinary Trax hosts

```csharp from=Trax.Samples/samples/GraphQLClient/Trax.Samples.GraphQLClient.BillingServer/BillingServerHost.cs
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Mediator.Extensions;
// ...
public static WebApplication Build(string[] args)
{
    var builder = WebApplication.CreateBuilder(args);
// ...
    builder.Services.AddAuthorization();

    builder.Services.AddTrax(trax =>
        trax.AddEffects(effects => effects.UseInMemory().AddJson())
            .AddMediator(mediator =>
                mediator
                    .ScanAssemblies(typeof(IGetInvoiceTrain).Assembly)
                    .AllowMissingAuthorizationService()
            )
    );
// ...
    builder.Services.AddTraxGraphQL();
    builder.Services.AddHealthChecks().AddTraxHealthCheck();

    var app = builder.Build();
    app.UseTraxGraphQL();
    app.MapHealthChecks("/trax/health");
    return app;
}
```

`BillingServerHost.Build` is shared by the billing server's own `Program.cs`, the Gateway and the
E2E suite; `InventoryServerHost` has the same shape. The one billing train is `[TraxAllowAnonymous]` and
`[TraxQuery(Namespace = "billing")]`, which serves it at `discover { billing { getInvoice(input: ...) } }`. The
clients read no schema at run time, so the servers keep Trax's default and serve introspection in Development only.

### A document per operation

```csharp from=Trax.Samples/samples/GraphQLClient/Trax.Samples.GraphQLClient.Gateway/Documents/GatewayDocuments.cs
public static class GatewayDocuments
{
    /// <summary>The inventory server's <c>getProduct</c>, under its <c>inventory</c> namespace.</summary>
    public static readonly TraxDocument<ProductVariables, InventoryData> GetProduct = new(
        "GetProduct",
        TraxOperationKind.Query,
        Id: null,
        "query GetProduct($input: GetProductInput!) { discover { inventory { getProduct(input: $input) { sku name quantityOnHand } } } }"
    );
// ...
}
```

A `TraxDocument<TVariables, TResult>` holds the operation's name, kind and text. `Id` is null, so the document is sent
as text; a host that registers it as a persisted operation is sent its id instead. `ProductVariables` is serialized as
the variables (`{ "input": { "sku": "SKU-1" } }`) and `InventoryData` is read from `data`, one record per level:
`discover`, `inventory`, then `getProduct`.

### One client per server

```csharp from=Trax.Samples/samples/GraphQLClient/Trax.Samples.GraphQLClient.Gateway/Program.cs
// Trax.Client refuses an HttpClient that follows redirects, which could carry a request somewhere
// the caller never named.
using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
// ...
var inventoryClient = ClientFor(http, new Uri($"{inventoryUrl}/trax/graphql"));
var billingClient = ClientFor(http, new Uri($"{billingUrl}/trax/graphql"));
// ...
var product = await inventoryClient
    .SendAsync(GatewayDocuments.GetProduct, new ProductVariables(new GetProductInput("SKU-1")))
    .ConfigureAwait(false);
// ...
var crossed = await inventoryClient
    .SendAsync(GatewayDocuments.GetInvoice, new InvoiceVariables(new GetInvoiceInput("INV-1")))
    .ConfigureAwait(false);
output.Say(
    crossed.Errors.Count > 0
        ? "serverB refused a billing query (schema isolation holds)"
        : "UNEXPECTED: the inventory server answered a billing query"
);
// ...
static TraxClient ClientFor(HttpClient http, Uri endpoint) =>
    new(new TraxHttpTransport(new TraxHttpTransportOptions { Http = http, Endpoint = endpoint }));
```

`inventoryUrl` and `billingUrl` are `http://localhost:5310` and `http://localhost:5311`, where the Gateway starts the
two servers in-process. The client names the server, and the two may share one `HttpClient`. Sending `GetInvoice`
through the inventory client gets an answer whose `Errors` holds the inventory server's validation error, because its
schema has no `billing` namespace; `Failure` is null, since the server answered, and nothing is thrown.

## Tests

```bash
dotnet test tests/Trax.Samples.GraphQLClient.E2E
```

`ServerClientsE2ETests` boots both Trax servers with `WebApplicationFactory` and builds a `TraxClient` for each over
the factory's in-process `HttpClient`, created with `AllowAutoRedirect = false` and declared with
`HandlerFollowsNoRedirects`: each client reads from its own server, unknown ids fall back, and a document sent to the
wrong server comes back refused. `IntrospectionPostureE2ETests` checks that both servers serve their schema in
Development and refuse introspection in Production. `PlayerClientE2ETests` runs the player sample's documents against
its server: the root field and the `discover.players` envelope return the same player, an unknown id is null data
rather than a failure, and a rename answers with the renamed player.

## SDK Reference

> [TraxClient](/docs/sdk-reference/client-api/dotnet-client) | [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql)
