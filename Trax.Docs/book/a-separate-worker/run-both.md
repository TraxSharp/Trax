---
title: "11.7 Run both"
description: "Chapter 11 of the Trax book, section 7: Run both."
type: tutorial
area: general
parent: "11. A separate worker"
grand_parent: The Trax book
nav_order: 7
snippet_context: none
follows: book/a-separate-worker/the-worker
---

# 11.7 Run both

In one terminal, the hub:

```bash
dotnet run --project Shopfront.Hub --urls http://localhost:5080
```

In a second, the worker:

```bash
dotnet run --project Shopfront.Worker --urls http://localhost:5081
```

Place an order as `ada`, as in chapter 7:

```bash
ADA=$(curl -s http://localhost:5080/dev/token -H 'Content-Type: application/json' \
  -d '{"name":"ada","roles":["Customer"]}' | jq -r .token)
curl -s http://localhost:5080/trax/graphql -H "Authorization: Bearer $ADA" \
  -H 'Content-Type: application/json' -d '{
  "query": "mutation Place($input: PlaceOrderInput!) { dispatch { placeOrder(input: $input) { externalId output { orderId total } } } }",
  "variables": { "input": { "paymentToken": "tok_visa", "lines": [{ "sku": "MUG", "quantity": 1 }] } }
}'
```

`PlaceOrder` answers as soon as the order is confirmed, and the hub's log shows fulfilment queued:

```text
info: Shopfront.Trains.PlaceOrder.Junctions.QueueFulfilmentJunction[0]
      Queued fulfilment of 8fb0141d-1862-413b-9be1-b3940eef2453 as work queue entry 2
```

The worker's log picks it up and packs it, ten seconds later:

```text
info: Shopfront.Trains.FulfilOrder.Junctions.PackOrderJunction[0]
      Packing order 8fb0141d-1862-413b-9be1-b3940eef2453
info: Shopfront.Trains.FulfilOrder.Junctions.PackOrderJunction[0]
      Packed order 8fb0141d-1862-413b-9be1-b3940eef2453 as PKG-8FB0141D
```

In the console, **System** > **Hosts** now lists two processes, each named by its machine and
process id, with how many runs each has run. **Runs** > **All runs** records the machine each run
ran on; on one machine that
is the same name for both, and on separate machines it tells them apart.

The supplier switch from chapter 10 is on the worker now, at its own address, because that is
where the restock runs:

```bash
curl -X POST http://localhost:5081/dev/supplier/down
```

The next restock the worker runs fails, as in chapter 10. Bring the supplier back with
`/dev/supplier/up` on the same port. A fake keeps its state in one process; the supplier a real shop
uses does not, and needs no switch.

One thing stops working live. A run's events start in the process that runs it, and fulfilment now
runs on the worker, so nothing on the hub hears them: `runProgress` for a fulfilment run, and the
console's live views of the worker's runs, stay quiet until you read them again. The runs are all
recorded; only the push is missing. Both processes need the same
[broadcaster](/docs/sdk-reference/configuration/use-broadcaster) for it, a RabbitMQ exchange each
registers with `UseBroadcaster(b => b.UseRabbitMq(...))`, and
[chapter 20](/docs/book/deploy/the-worker) adds one when Shopfront is deployed.

## SDK Reference

> [AddTraxWorker](/docs/sdk-reference/scheduler-api/add-trax-worker) | [ITrainExecutionService](/docs/sdk-reference/mediator-api/i-train-execution-service) | [Queued work](/docs/mediator/queued-work) | [Job submission](/docs/scheduler/job-submission) | [Structuring your application](/docs/reference/project-layout) | [Host tracking](/docs/effect/host-tracking) | [UseBroadcaster](/docs/sdk-reference/configuration/use-broadcaster)

---

Next: [11.8 Kill the worker mid-run](/docs/book/a-separate-worker/kill-the-worker-mid-run)
