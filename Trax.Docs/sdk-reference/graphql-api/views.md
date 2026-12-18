---
title: Views root
description: "Reference for the views GraphQL root: one query field and one push per view a host serves from features, read only by the view's readers."
type: reference
area: api
surface: graphql
package: Trax.Api.GraphQL
parent: GraphQL API
grand_parent: SDK Reference
nav_order: 14
source:
  - Trax.Api/src/Trax.Api.GraphQL/TypeModules/MachineViewTypeModule.cs
  - Trax.Api/src/Trax.Api.GraphQL/TypeModules/MachineViewTypeModule.Push.cs
  - Trax.Api/src/Trax.Api.GraphQL/TypeModules/MachineViewChangedStream.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/FromIr/MachineViewCatalog.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/FromIr/MachineViewReader.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Services/ViewDocuments.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Services/ViewDocument.cs
---

# Views root

A host that serves machines from features
([`ServeFeatures`](/docs/sdk-reference/statemachine-api/add-state-machines)) serves each view its `host.json` declares
as a query field under `views`, and pushes it as a subscription field, `<view>ViewChanged`. A view shows fields of the machines it reads: the instances of a user machine the caller may read (their own, and every owner's for a role
the machine is read by), and the one instance of a system machine at its key. Who may read a view is its readers, the actors the
features show reading it ([feature files](/docs/reference/feature-files)). The decision is
[ADR 0058](https://github.com/TraxSharp/Trax/blob/main/Trax.Docs/adr/0058-features-and-a-glossary-are-a-source-of-machines.md).

## Members

| Field | Type | Answers |
| --- | --- | --- |
| `views` | `ViewsQueries!` | The views, on the query root only. There is no `views` field on a host that registers none. |
| `views.<view>` | `<View>View!` | The view, for the caller. The field is the view's name in camelCase (`shop sign` is `shopSign`), its type the name in PascalCase with `View` after it (`ShopSignView`). |
| `views.<view>.<machine>` | `[<View><Machine>Row!]!` | For a user machine: the caller's newest instances, at most `ViewRowLimit` of them, oldest first. The field is the machine's field under `machines` (`v-order` is `vOrder`). |
| `views.<view>.<machine>` | `<View><Machine>Row` | For a system machine: its instance at the view's key, or null before the host has started it. |
| `<row>.id` | `UUID!` | The instance's id. |
| `<row>.<field>` | see below | One field per field the view shows of that machine, under the view's name for it. |
| `<view>ViewChanged` | `<View>View!` | The view's push, on the subscription root: the view as `views.<view>` answers it, at once and again whenever a write changes what it shows the caller (`returns` is `returnsViewChanged`). |

A field `from` a machine's `state` is a `String`: the state's label when the view gives `labels` for it, the state's
name otherwise. A field `from` a context field has the GraphQL type the machine's record gives that field, as on the
machine's own operations ([Machines root](/docs/sdk-reference/graphql-api/machines)).

A dictionary context field (an `object` whose `values` share one schema) arrives as a list of key and value pairs,
not as a JSON object: a field whose values are integers is `[KeyValuePairOfNullableStringAndInt64!]`, each item
`{ key value }`. The key is a nullable `String`, so the client `trax client` generates types it `key: string | null`,
and the list itself is nullable.

## Example

```graphql
query {
  views {
    bookings { booking { id seat status } }
    departures { flight { id status } }
  }
}
```

```graphql
subscription {
  returnsViewChanged { orderReturn { id status } }
}
```

## Behavior

- **Who reads.** A caller with no user key is refused with `UNAUTHENTICATED`. A view whose readers are not anyone
  signed in is read by a caller in one role of every role set they name; anyone else is refused with `FORBIDDEN`
  before anything is read. Both are GraphQL errors whose `extensions.code` is the code.
- **What is read.** The caller's own instances (owner `user`, with the caller's user key), and the system
  instance at the key the view names. Another user's instance is in a view only for a caller who holds a role the
  machine is read by (`Read by:`), and each such read is audited.
- **How many.** A user machine's list is the caller's newest instances, by when each was created, at most
  [`StateMachineOptions.ViewRowLimit`](/docs/sdk-reference/statemachine-api/add-state-machines#options) of them
  (100 unless the host sets it), listed oldest first. An older instance is not in the view, and there is no paging
  argument; the machine's own `get` still reads it by id.
- **Each machine's read rule.** A user machine the view reads holds the caller to its own read rule too, checked as
  its `get` checks it, at every read. A caller the view admits but the machine's rule refuses (an owner who lost a
  role the machine's `read` names) gets an empty list for that machine, not an error, and the rest of the view reads
  as usual. A system machine has no read rule of its own: its instance is read under the view's readers alone.
- **Names.** A view's name is words of ASCII letters and digits split by spaces, hyphens or underscores, the first
  starting with a letter. No two views fold to one PascalCase name (`order status` and `order-status`), and no two
  name one row type (`pinned sticky` reading `note` and `pinned` reading `sticky-note` are both
  `PinnedStickyNoteRow`). The glossary's and the host file's readers refuse a view that breaks either rule, so
  `from-gherkin --check` fails on it, naming the view. A field it shows is a
  GraphQL name (letters, digits and `_`, not starting with a digit or `__`) and is not `id`, which is the instance's.
  Any other name refuses the host with an `InvalidOperationException` naming the view and the field when the schema
  builds.
- **The push.** `<view>ViewChanged` admits the callers the query admits, and is refused the same way; the readers
  and the endpoint policy are asked again at every connection re-check, and a caller they no longer admit is sent a
  `TRAX_AUTHORIZATION` error that ends the stream. Its first event is the view as it reads when the subscription
  opens. After that it listens to the host's change feed, the one the per-instance pushes use, and reads the view
  again after a write to a machine the view reads that the caller may see: their own instance, a system instance,
  or any owner's of a machine whose `readBy` the caller holds. A burst of writes is read once, and a read that shows
  the same as the last event sent sends nothing, so a write to another customer's order is never a signal. Each
  event is the whole view. A row of another owner's instance is recorded in `trax.machine_read` the first time the
  push shows it, not on every read. A caller holds at most 10 pushes of one view (`TOO_MANY_SUBSCRIPTIONS` past
  that). A machine whose own push would be named the same (a machine `orders-view` beside a view `orders`) refuses
  the host when the schema builds.
- **Registration order.** The machines directory, and with it the views, are registered before `AddTraxGraphQL()`.
  A host that registers views after it has no `views` root, and refuses to start with an `InvalidOperationException`
  naming them ([registration order](/docs/reference/registration-order)).

### Persisted documents

With [persisted operations](/docs/sdk-reference/persisted-operations/use-persisted-operations) on, the host
registers one document per view, selecting every field the view shows, and one for its push with the same
selection, so a host that requires persisted operations
serves its views with no upload. The id is `trax_view_<view>_<shapeHash><textHash>`, `<view>` being the view's field
under `views` (`<view>ViewChanged` for the push), hashed as a train's documents are: a client built against one shape of a view is told
`CLIENT_OUTDATED` once the shape changes. The documents live under the null tenant, and the `trax_view_` prefix is
reserved: upload, deactivate and restore refuse it (`RESERVED_ID`). The view's readers still decide who reads it;
the document only lets the host run it. A generated client finds each view's document under `Views`, and its push's under `ViewPushes`, in the
[client manifest](/docs/sdk-reference/statemachine-api/client-manifest).

## See also

- [Machines root](/docs/sdk-reference/graphql-api/machines): the machines a view reads, served as typed operations.
- [Feature files](/docs/reference/feature-files): where a view and its readers come from.
- [Error codes](/docs/sdk-reference/graphql-api/error-codes): `UNAUTHENTICATED`, `FORBIDDEN`, `CLIENT_OUTDATED`.
