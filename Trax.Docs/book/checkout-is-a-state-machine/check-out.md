---
title: "12.7 Check out"
description: "Chapter 12 of the Trax book, section 7: Check out."
type: tutorial
area: general
parent: "12. Checkout is a state machine"
grand_parent: The Trax book
nav_order: 7
snippet_context: none
follows: book/checkout-is-a-state-machine/serve-it
---

# 12.7 Check out

Start the hub and the worker as before, and sign in as `ada`. Start a checkout:

```bash
ADA=$(curl -s http://localhost:5080/dev/token -H 'Content-Type: application/json' \
  -d '{"name":"ada","roles":["Customer"]}' | jq -r .token)
G=http://localhost:5080/trax/graphql
curl -s $G -H "Authorization: Bearer $ADA" -H 'Content-Type: application/json' \
  -d '{"query":"mutation { machines { checkout { start(requestId: \"r-1\") { id state dueAt } } } }"}'
```

```json
{"data":{"machines":{"checkout":{"start":{"id":"687a7aaa-0807-467d-9093-6e88eb0b4ac0","state":"Cart","dueAt":"2026-10-18T22:46:29.565068Z"}}}}}
```

The checkout is in `Cart`, and `dueAt` is when the two-hour timer fires. Every write carries a
`requestId` of the caller's choosing, so a request sent twice is applied once.

## Follow it from a second device

Ada can have the same checkout open on her phone while she fills it in on her laptop. The phone
subscribes to it, and the server pushes the checkout to it whole each time anything moves it:

```graphql
subscription($id: UUID!) {
  checkoutChanged(id: $id) { revision state context { lines { sku quantity } address } problem { code message } }
}
```

A subscription runs over a socket, with the token in the socket's `connection_init` payload
(`authToken`) rather than a header; [How subscriptions work](/docs/api/how-subscriptions-work) has
the details. Subscribe as `ada` with the checkout's id from any `graphql-ws` client and leave it
open while you send the moves below. The first event arrives as soon as you subscribe, and each
move after it arrives as an event with a higher `revision`:

```json
{"data":{"checkoutChanged":{"revision":1,"state":"Cart","context":{"lines":null,"address":null},"problem":null}}}
```

Someone else gets nothing. Sign in as `grace`, another customer, and subscribe with the same id:
the stream sends one event and ends.

```json
{"data":{"checkoutChanged":{"revision":null,"state":null,"context":null,"problem":{"code":"NOT_FOUND","message":"There is no instance with this id that you may watch."}}}}
```

Her `get` for that id answers `null`. Both are what she would see for a checkout that does not
exist: the `Get` and `Watch` rules in 12.5 say `OwnerOnly()`, and a refused read is not told apart
from a missing one, so the answer does not even confirm the id is real. The storefront follows a
checkout the same way from chapter 18, with a generated hook.

## Move it through checkout

Try to give an address with nothing in the cart:

```bash
ID=<the id>
curl -s $G -H "Authorization: Bearer $ADA" -H 'Content-Type: application/json' -d '{
  "query": "mutation($id: UUID!) { machines { checkout { setAddress(id: $id, input: { address: \"1 Main St\" }, requestId: \"r-2\") { state problem { code message } } } } }",
  "variables": { "id": "'$ID'" }
}'
```

```json
{"data":{"machines":{"checkout":{"setAddress":{"state":null,"problem":{"code":"GUARD_FAILED","message":"Put something in the cart and give an address to send it to."}}}}}}
```

The guard refused it with its reason, as data, and the checkout stayed in `Cart`. Put two mugs in
the cart, then give the address, choose how to pay and place the order:

```bash
send() { curl -s $G -H "Authorization: Bearer $ADA" -H 'Content-Type: application/json' -d '{
  "query": "mutation($id: UUID!) { machines { checkout { '"$1"' { state context { lines { sku quantity } address paymentToken } problem { code } } } } }",
  "variables": { "id": "'$ID'" } }'; echo; }
send 'setLines(id: $id, input: { lines: [{ sku: \"MUG\", quantity: 2 }] }, requestId: \"r-3\")'
send 'setAddress(id: $id, input: { address: \"1 Main St\" }, requestId: \"r-4\")'
send 'choosePayment(id: $id, input: { paymentToken: \"tok_visa\" }, requestId: \"r-5\")'
send 'placeOrder(id: $id, requestId: \"r-6\")'
```

```json
{"data":{"machines":{"checkout":{"setLines":{"state":"Cart","context":{"lines":[{"sku":"MUG","quantity":2}],"address":null,"paymentToken":null},"problem":null}}}}}
{"data":{"machines":{"checkout":{"setAddress":{"state":"Address","context":{"lines":[{"sku":"MUG","quantity":2}],"address":"1 Main St","paymentToken":null},"problem":null}}}}}
{"data":{"machines":{"checkout":{"choosePayment":{"state":"Payment","context":{"lines":[{"sku":"MUG","quantity":2}],"address":"1 Main St","paymentToken":"tok_visa"},"problem":null}}}}}
{"data":{"machines":{"checkout":{"placeOrder":{"state":"Placing","context":{"lines":[{"sku":"MUG","quantity":2}],"address":"1 Main St","paymentToken":"tok_visa"},"problem":null}}}}}
```

The checkout is in `Placing`, where it waits for the next chapter. The subscription saw each of
those moves as it was made.

The hub warns once, at start, that persisted operations are not enforced, and logs each inline
document shadow mode lets through:

```text
warn: Trax.Api.GraphQL.PersistedOperations[0]
      Persisted-operation enforcement is OFF, with shadow logging on. Every inline query this endpoint serves will execute, so per-type [TraxAuthorize] is the only boundary in front of it. If enforcement is keyed on the environment, an environment holding production data but running as Development is running without it.
...
      Trax persisted-operations observed inline query (operationName=(null), willReject=False)
```

`willReject=False` says the host would have run it even with enforcement on. That is the number
to watch while shadow mode lasts.

## SDK Reference

> [Machine](/docs/sdk-reference/statemachine-api/machine) | [Rules](/docs/sdk-reference/statemachine-api/rules) | [AddStateMachines](/docs/sdk-reference/statemachine-api/add-state-machines) | [Machines over GraphQL](/docs/sdk-reference/graphql-api/machines) | [UsePersistedOperations](/docs/sdk-reference/persisted-operations/use-persisted-operations) | [trax CLI](/docs/reference/cli)

---

Next: [12.8 Export the definition](/docs/book/checkout-is-a-state-machine/export-the-definition)
