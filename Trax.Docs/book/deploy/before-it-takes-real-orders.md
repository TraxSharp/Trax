---
title: "19.10 Before it takes real orders"
description: "Chapter 19 of the Trax book, section 10: Before it takes real orders."
type: tutorial
area: general
parent: "19. Deploy"
grand_parent: The Trax book
nav_order: 10
snippet_context: none
follows: book/deploy/the-console
---

# 19.10 Before it takes real orders

- **HTTPS** in front of the hub, terminated at the ingress or the load balancer.
- **Secrets** from a secret store, not a file in the repository.
- **Fakes.** The payment provider, the courier, the supplier and the warehouse are fakes, registered
  in `AddShopfront`. Each is an interface, so a real one replaces it there, and nothing else
  changes.
- **A second hub** needs persisted-operation changes broadcast between hubs: replace `SingleNode()`
  with `UseRabbitMqInvalidation(rabbitMq, o => o.SigningKey = broadcastKey)`. Only one hub runs the schedule at a time; the others
  serve. Not yet, though: a hub that restarts fails the runs live on the others, so `trax deploy` refuses a
  second copy of a service that serves the API or runs the scheduler. Scale the workers instead.

- **One command.** `trax deploy` writes this chapter's compose stack from what the hub and the worker report they
  need: [Deploy a Trax app](/docs/reference/deploy-a-trax-app). Its AWS target refuses Shopfront for now, because
  the hub and the worker broadcast through RabbitMQ and an AWS stack does not provide it yet.

## What we have

Shopfront, deployed: a hub that serves the storefront and the console, workers that run the jobs,
and the two sharing one Postgres and one RabbitMQ. That is the end of the book.

---

That is the end of the book. [Back to the contents](/docs/book).
