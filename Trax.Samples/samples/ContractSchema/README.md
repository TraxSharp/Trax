# Contract schema

Tracker is an app that publishes the GraphQL schema a server must serve for it, and owns it:
[`contracts/tracker.graphql`](Trax.Samples.ContractSchema.Widgets/contracts/tracker.graphql). Widgets is a Trax host
that serves that file as written at `/tracker/graphql`, with each root field answered by one of its trains. It has
nothing of its own to serve, so it builds no trax schema and maps no `/trax/graphql`.

| Field | Train | What it shows |
|---|---|---|
| `Query.server` | `ServerTrain` | A field anyone may read: `[TraxAllowAnonymous]` |
| `Query.item` | `ItemTrain` | A field for a signed-in caller; anyone else is told `UNAUTHENTICATED` |
| `Query.session` | `SessionTrain` | `state` and `actions` from the caller's own participation machine and its `availableEvents` |
| `Mutation.fileWork` | `FileWorkTrain` | `Idempotent("input.idempotencyKey")`: a retried call files nothing more |
| `Mutation.joinSession` | `JoinSessionTrain` | Moves the machine, then tells the session's followers with a `ContractTopicEvent` |
| `Subscription.sessionChanged` | `SessionTopicTrain`, `SessionTrain` | A push only a caller who joined may follow; anyone else is refused, and reads `session` instead |

The host does not start if a field has no train, or a train's input or answer does not fit its field. The contract is
held to every protection the trax schema has: depth and cost limits, the operation cap, POST only, socket origins and
socket authentication with its re-check.

## Run it

```bash
dotnet run --project Trax.Samples/samples/ContractSchema/Trax.Samples.ContractSchema.Widgets
```

```bash
curl -s http://localhost:5296/tracker/graphql -H 'Content-Type: application/json' \
  -d '{"query":"{ server { name version features } }"}'

curl -s http://localhost:5296/tracker/graphql -H 'Content-Type: application/json' \
  -H 'X-Api-Key: kim-key-do-not-use-in-production' \
  -d '{"query":"{ session(id: \"s1\") { state actions } }"}'
```

Runs, drafts and the participation machine are kept in memory, so the sample needs no database. The demo keys, Kim's
and Sam's, exist only in Development.

## Tests

`Trax.Samples/tests/Trax.Samples.ContractSchema.E2E` hosts Widgets on a free port and calls it as Tracker's client
does, through `Trax.Client`: the file served as written, the push, the refused push read instead, and the trax schema's
protections against the contract. `Ollo/` serves and calls Ollo's own `ollo-context.graphql`, copied unchanged.

The how-to is [Serve a schema someone else owns](https://traxsharp.net/docs/api/serve-a-schema-someone-else-owns).
