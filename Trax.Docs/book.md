---
title: The Trax book
description: "A tutorial series that builds one shop with Trax, from its first train to scenarios, a React storefront, a drained release, staff and a support agent."
type: landing
area: general
section: Tutorials
nav_order: 2
---

# The Trax book

The book builds one application, a small shop called Shopfront, from an empty folder to a deployed
API with a React storefront. Each chapter starts from where the last one stopped, adds one part of
Trax, and ends with something you can run and look at. Read it in order.

The [quick start](/docs/getting-started) is the short version: one train, recorded, scheduled and
served in an afternoon. The book covers the same ground more slowly and then keeps going.

Every C# block in the book compiles in CI against the release the site was published from, as in the
quick start, and each chapter compiles as the whole project so far.

## The chapters at a glance

| Part | Chapter | What Shopfront gains | Trax feature |
|---|---|---|---|
| Trains | [1. An order is a train](/docs/book/an-order-is-a-train) | placing an order | trains, junctions, Memory |
| | [2. Testing PlaceOrder](/docs/book/testing-place-order) | a test project | junction, train and host tests, architecture guards |
| | [3. Every order is recorded](/docs/book/every-order-is-recorded) | Postgres, a failing payment | the run record, failure classes |
| | [4. The shop's own data](/docs/book/the-shops-own-data) | products, stock, orders | domain data contexts |
| | [5. Does this order look like fraud](/docs/book/does-this-order-look-like-fraud) | a fraud check | decisions and deciders |
| The API | [6. Customers and staff](/docs/book/customers-and-staff) | sign-in | authentication and authorization |
| | [7. Serve it over GraphQL](/docs/book/serve-it-over-graphql) | the API | queries, mutations, query models |
| | [8. The operations console](/docs/book/the-operations-console) | a staff view of every run | the console |
| Running it for real | [9. Scheduled work](/docs/book/scheduled-work) | a nightly stock report | schedules, dependent jobs |
| | [10. Failures, retries and dead letters](/docs/book/failures-retries-and-dead-letters) | a supplier sync | retries, dead letters, lifecycle hooks |
| | [11. A separate worker](/docs/book/a-separate-worker) | fulfilment on its own process | queued work, workers, recovery |
| Machines | [12. Checkout is a state machine](/docs/book/checkout-is-a-state-machine) | checkout | machines, guards, timers |
| | [13. The machine places the order](/docs/book/the-machine-places-the-order) | checkout runs the order | invoking a train, child machines |
| | [14. Returns are written as features](/docs/book/returns-are-written-as-features) | returns | machines derived from scenarios and a lexicon |
| Composition | [15. Checks in parallel, and resuming](/docs/book/checks-in-parallel-and-resuming) | courier rates side by side | `Parallel`, checkpoints |
| | [16. Refunding a return](/docs/book/refunding-a-return) | refunds for accepted returns | one-off jobs, decisions replayed on retry |
| The storefront | [17. A generated client](/docs/book/a-generated-client) | a React storefront | generated clients |
| | [18. Checkout in the browser](/docs/book/checkout-in-the-browser) | checkout in React | the TypeScript twin |
| | [19. Require persisted operations](/docs/book/require-persisted-operations) | only known documents run | persisted operations |
| Shipping it | [20. Deploy](/docs/book/deploy) | a hub and its workers, deployed | `trax deploy`, migrations, drains, health checks |
| People in the loop | [21. Staff decide returns](/docs/book/staff-decide-returns) | a staff page | reading and moving across owners, pushed views |
| | [22. A support agent](/docs/book/a-support-agent) | an agent that files returns from emails | an agent held to the features' grants |

[What Trax does](/docs/what-trax-does) has the same features grouped by capability, with the page
that explains each.

## What we build

Shopfront sells a small catalogue. Customers browse it, check out and follow their order. Staff
manage stock and see every order. Behind that:

- placing an order prices the cart, reserves stock, takes a payment from a fake provider that
  sometimes fails, and confirms the order;
- customers sign in and see only their own orders, and staff see every run in the operations
  console;
- a nightly job writes a stock report, and a supplier sync is retried when the supplier is down;
- fulfilment runs on a separate worker process;
- checkout is a state machine the browser and the server share, followed live from a second
  device and hidden from everyone but its owner;
- returns are written as scenarios, and their machine is derived from them;
- an accepted return is refunded in a run of its own, retried when it fails without paying twice;
- the storefront is a React app over a client generated from the API;
- a release stops the running version taking new work and waits for what it is busy with
  before it replaces it;
- staff accept or refuse returns on a page that updates as they change;
- a support agent files returns from customers' emails, held to the same rules as a customer.

The book starts from the bottom: a train, then the API around it, then machines written in C#,
and only then machines written as scenarios. If you came for the scenarios, [chapter
14](/docs/book/returns-are-written-as-features) is where they start. It builds on a train
(chapter 1), sign-in (chapter 6), the worker (chapter 11) and a served machine (chapters 12 and
13), so skim those first. [Write machines as features](/docs/statemachine/write-machines-as-features)
is the same ground without the shop.

## Part 1: Trains

### [1. An order is a train](/docs/book/an-order-is-a-train)

Create the project and write `PlaceOrder` as a train of small junctions: price the cart, reserve
stock, take the payment, confirm. Run it in-process with in-memory storage and print what each
junction did.

You learn: trains, junctions, Memory, `TrainException`, cancellation, and the check that refuses to
start an application whose chain cannot run.

### [2. Testing PlaceOrder](/docs/book/testing-place-order)

Add a test project. Test each junction on its own, the whole train through the train bus, and the
host as a client calls it.

You learn: unit tests for internal junctions, train tests on in-memory storage, host tests, and
the architecture guards.

### [3. Every order is recorded](/docs/book/every-order-is-recorded)

Move to Postgres. Every run of `PlaceOrder` is now a row with its input, output, timing and, when it
fails, the junction and exception. Make the payment provider fail one call in five, give the stock
back when it does, and read the failed runs back.

You learn: the effect system, metadata, junction logging, failure classes, and keeping a secret
out of the record with `[TraxSensitive]`.

### [4. The shop's own data](/docs/book/the-shops-own-data)

Give Shopfront a database of its own beside Trax's: products with their stock, and the orders
placed against them. Reserve stock in a transaction, and store each confirmed order.

You learn: domain data contexts, their companion interfaces, creating their schema at startup,
and testing against a real database.

### [5. Does this order look like fraud](/docs/book/does-this-order-look-like-fraud)

Stop an order that looks like fraud before it is charged, with a rule the train asks rather than
an `if` inside a junction. Then try a second rule beside the first without letting it decide.

You learn: decisions, deciders, decision recording, shadow deciders, and testing a decision.

## Part 2: The API

### [6. Customers and staff](/docs/book/customers-and-staff)

Add sign-in. A customer places orders as themselves and reads only their own orders, and a member
of staff reads all of them.

You learn: authentication, `[TraxAuthorize]`, taking the caller from the principal rather than the
input, owner-scoped rows, and the startup checks that refuse an unguarded train.

### [7. Serve it over GraphQL](/docs/book/serve-it-over-graphql)

Expose the catalogue to everyone, `PlaceOrder` to customers, and the orders to their owners.
Follow an order's progress while it runs.

You learn: `[TraxQuery]` and `[TraxMutation]`, query models, and following a run with
`[TraxRunProgress]`.

### [8. The operations console](/docs/book/the-operations-console)

Open the operations console as a member of staff: every run, its input and output, the junction
that failed and the decisions it made.

You learn: the operations namespace, gating it to a role, and the console.

## Part 3: Running it for real

### [9. Scheduled work](/docs/book/scheduled-work)

Add the nightly stock report and a low-stock check that runs after it. Watch both in the console,
then skip the report on public holidays.

You learn: the scheduler, cron and interval schedules, dependent manifests, exclusions and misfire
policies.

### [10. Failures, retries and dead letters](/docs/book/failures-retries-and-dead-letters)

Sync stock from a supplier that is sometimes down. Retry it with backoff, exhaust the retries,
find it among the dead letters, and requeue it once the supplier is back.

You learn: retries, dead letters, decisions replayed on a requeue, and lifecycle hooks.

### [11. A separate worker](/docs/book/a-separate-worker)

Queue fulfilment after each order and move it to a worker process of its own. Cap it to two at a
time, kill the worker mid-run and see what happens to the run.

You learn: queueing through the mediator, trains in a class library, workers, capping queued
work, host tracking, and recovering a run whose worker died.

## Part 4: Machines

### [12. Checkout is a state machine](/docs/book/checkout-is-a-state-machine)

Rewrite checkout as a machine: cart, address, payment, placing. Each move is a typed mutation, the
server applies it, and an abandoned cart is cleared on its own. Serving a machine turns on
persisted operations, logging what they would refuse rather than refusing it.

You learn: authoring a machine, guards, timers, an authorization rule on every event, serving a
machine as its own API, following it from a second device, and persisted operations in shadow
mode.

### [13. The machine places the order](/docs/book/the-machine-places-the-order)

When checkout reaches `Placing`, the machine invokes `PlaceOrder` as the checkout's owner and moves
on with its result: placed, or failed and ready to retry without charging twice. A placed order's
parcel is a child machine the checkout waits on.

You learn: invoking a train from a state, routing its outcome back into the machine, idempotent
charges, and spawning a child machine.

### [14. Returns are written as features](/docs/book/returns-are-written-as-features)

Write returns as scenarios in a feature file, with a lexicon that says what their words mean,
instead of a class. `trax machine from-gherkin` derives the machine: its states, its guard and message, who may do what, the train it runs and a
view of a customer's returns. The hub serves it beside checkout, and the scenarios run as its
tests. The trains stay C#, and so does checkout.

You learn: scenarios and a lexicon as a source of machines, reviewing access as a file, the
console's event-storming board, and running features in memory and against the hub.

## Part 5: Composition

### [15. Checks in parallel, and resuming](/docs/book/checks-in-parallel-and-resuming)

Choose fulfilment's box and ask the courier's rates side by side, then buy the label. Put a
checkpoint after the label is bought, so a fulfilment that fails later resumes there.

You learn: `Parallel` and its branches, checkpoints, and resuming a run from the console and from
GraphQL.

### [16. Refunding a return](/docs/book/refunding-a-return)

Refund a return once the shop accepts it, in a run of its own on the worker. The refund asks
whether the order went wrong or the customer changed their mind, and whether it can be paid
without a person checking it. A refund that fails is retried with the same answers, and a
checkpoint keeps the retry from refunding twice.

You learn: scheduling a one-off job with retries, `Decide` with two questions, a decider, answers
replayed on a retry, and what a step after a checkpoint may take.

## Part 6: The storefront

### [17. A generated client](/docs/book/a-generated-client)

Write the storefront's GraphQL documents, export the client manifest from the host and generate a
typed React client with `trax client`. Build the catalogue page and the order page.

You learn: client documents, the client manifest, `trax client`, typed functions, following a run
from the browser, and `--check` in CI.

### [18. Checkout in the browser](/docs/book/checkout-in-the-browser)

Drive checkout from React with the generated hooks. The browser predicts each move with the
machine's twin and the server confirms it.

You learn: the TypeScript twin and the generated machine hooks.

### [19. Require persisted operations](/docs/book/require-persisted-operations)

Turn persisted operations from logging to refusing. Shopfront then runs only the documents its
storefront wrote, the ones it generates for its machines, and the console's.

You learn: requiring persisted operations, registering a frontend's documents, and what stops
working when text is refused.

## Part 7: Shipping it

### [20. Deploy](/docs/book/deploy)

Deploy the hub and its workers with `trax deploy`, against one Postgres and RabbitMQ, in
Production: as a compose stack on your machine, then on a Kubernetes cluster from the same file.
Migrate the shop's schema with EF Core in the deploy's migrate step, add health checks, release a
new version over a running one, and decide what guards the console.

You learn: the [deployment topologies](/docs/reference/deployment-topologies), EF migrations
beside Trax's own, broadcasting runs between processes, health checks, what each process reports it
needs, `trax.deploy.json`, the drain before a release, egress, and a rollback on a cluster.

## Part 8: People in the loop

### [21. Staff decide returns](/docs/book/staff-decide-returns)

Give staff a page that lists every order and every return as it changes, where they accept or
refuse the returns the check could not decide. The features grant staff the read and the two
moves; another customer still sees nothing of Ada's.

You learn: `Read by:` and `Moved by:`, a role granted a move on someone else's instance, and a
view pushed to the page as it changes.

### [22. A support agent](/docs/book/a-support-agent)

Add a support agent that fills in and sends customers' returns from their emails. It is granted
those two moves and no others: a return with no reason is refused it as it is refused a customer,
and accepting one is staff's.

You learn: an agent as an actor with its own role, held to the same rules as people.

## Where to go next

- [1.1 Requirements](/docs/book/an-order-is-a-train/requirements): start the book.
- [Shopfront](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples/book/Shopfront): the project
  the book ends with, every file as the last chapter leaves it, with its tests run in CI.
- [Samples](/docs/samples): complete applications that use the same pieces in other shapes.
