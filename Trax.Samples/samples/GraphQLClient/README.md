# GraphQLClient: calling GraphQL servers from .NET with Trax.Client

Calling GraphQL servers from .NET code with `Trax.Client`, the .NET client for any schema: a Trax
host's or anyone else's. Each document is typed by its variables and its data, and every answer is a
value (data, the server's errors, or a transport failure), so nothing here catches an exception.

What it proves:

- **One consumer, two Trax servers** (`Gateway`): a `TraxClient` per server, each sending to its own
  endpoint. A document written for the other server is refused by the server it reaches, with a
  GraphQL error in the answer rather than a throw. The servers are ordinary Trax hosts
  (`[TraxQuery(Namespace = ...)]` trains, in-memory effects) and the documents reach them through
  `discover { <namespace> { ... } }`.
- **A schema Trax does not own** (`Trax.Samples.GraphQLClient`): a plain HotChocolate server, read
  through its root field and through a `discover.players` envelope (the two must agree), and written
  to with a mutation.

The documents are written out by hand so the sample reads on its own. In an app,
`trax client --schema <server>.graphql --documents 'ops/*.graphql' --target dotnet` generates them
from the server's schema file, checking each against it, with a typed client over them.

| Project | Role |
|---|---|
| `Trax.Samples.GraphQLClient.InventoryServer` | Trax server: `discover { inventory { getProduct } }` |
| `Trax.Samples.GraphQLClient.BillingServer` | Trax server: `discover { billing { getInvoice } }` |
| `Trax.Samples.GraphQLClient.Gateway` | Starts both servers in-process, then calls each through its own client |
| `Trax.Samples.GraphQLClient` | A HotChocolate server and a `TraxClient` calling it |

## Run

From `Trax.Samples/` (no database or broker needed):

```bash
dotnet run --project samples/GraphQLClient/Trax.Samples.GraphQLClient.Gateway
dotnet run --project samples/GraphQLClient/Trax.Samples.GraphQLClient
```

The Gateway starts both servers in-process, on 5310 and 5311. Its clients read no schema, so the
servers may run in any environment; they serve introspection in Development only, as Trax does by
default.

Either server also runs on its own, in Development, on 5313 (inventory) or 5314 (billing):

```bash
dotnet run --project samples/GraphQLClient/Trax.Samples.GraphQLClient.InventoryServer
```

## Try it

The Gateway prints:

```text
serverB (inventory) -> Mechanical Keyboard, 42 on hand
serverC (billing)   -> invoice INV-1: 4999c (Paid)
serverB refused a billing query (schema isolation holds)
```

The player sample serves its schema on `http://localhost:5312` while it runs, and ends with
`player == discover path : True`. If the two reads disagree it says so and exits with 1.

## Tests

```bash
dotnet test tests/Trax.Samples.GraphQLClient.E2E
```

The suite boots both Trax servers with `WebApplicationFactory` and points a client at each
(`ServerClientsE2ETests`), checks that the servers refuse introspection in Production
(`IntrospectionPostureE2ETests`), and runs the player sample's documents against its server
(`PlayerClientE2ETests`).

Docs: <https://traxsharp.net/docs/samples/graphql-client>
