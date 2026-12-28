---
title: Home
description: "Trax .NET documentation home: what Trax is, and where to go to learn it, get a task done, understand how it works, or look something up."
type: landing
area: general
nav_order: 1
---

# Trax .NET

Trax makes sure a process happens in the right order, by the right people, with nothing skipped,
whether a person, a script or an AI agent is doing the work.

You define the process once, in C#. Any client can drive it, and the server checks every move and
refuses a bad one with a typed error that says why. Every run is recorded in your own database. Trax
is MIT licensed and targets .NET 10.

The rules can also be written as plain-English scenarios. One scenario reaches everyone who works
on the app:

![One scenario from the returns feature: when Ada sends a return that has no reason, she is told 'Say why you are sending it back.' and her return is still a draft. Each of six people takes words from it and gets one thing back. Product: has no reason becomes the rule that a return goes from Not sent to Being checked only with a reason. Frontend: the message, under the Reason field. QA: the scenario's name, as a passing test. Security: sends becomes who may send a return, customers and the support agent. Operations: is still a draft is the return's status in the console, Not sent. AI agents: an agent that sends it gets the same message.](/docs-images/one-sentence.svg)

The book's shop is written twice with the same behaviour and the same tests, once with Trax and once
by hand in plain ASP.NET Core, and CI builds and tests both. By hand it takes 9356 lines. With Trax it
takes 5022:

![The book's shop, written twice and counted with wc -l, feature by feature, plain ASP.NET Core against Trax. Checkout: 545 against 249. Placing an order: 580 against 453. Returns: 992 against 352. Refunds: 324 against 295. Fulfilment: 341 against 240. Scheduled work: 811 against 243. Runs and failures: 649 against 54. Data, sign-in, hosts: 1192 against 463. Pages: 319 against 317. Calls from the page: 557 against 34. Tests: 3046 against 2322. In all, 9356 lines against 5022. Trax also writes 3428 lines for you, the TypeScript client, its schema, the tests' C# client and the migration, counted on neither side.](/docs-images/with-and-without.svg)

The same four changes were made to both, each from the same starting point. Each takes fewer lines
with Trax ([the patches](https://github.com/TraxSharp/Trax/tree/main/Trax.Docs/tools/figures/changes)):

![What one change costs in the book's shop, written twice, plain ASP.NET Core against Trax: lines added and removed by hand, then the tokens they change and the files read to find where the change goes. Returns close 30 days after the order: 141 lines in 4 files against 92 lines in 5 files; 907 tokens, 23 files to read (1028 lines) against 610 tokens, 19 files to read (816 lines). An optional gift message at checkout: 96 lines in 11 files against 74 lines in 9 files; 591 tokens, 35 files to read (1899 lines) against 544 tokens, 23 files to read (584 lines). A finance role that reads every order and return: 92 lines in 13 files against 45 lines in 7 files; 479 tokens, 61 files to read (1893 lines) against 269 tokens, 15 files to read (614 lines). Rename ChoosePayment to SetPayment: 37 lines in 9 files against 12 lines in 4 files; 36 tokens, 35 files to read (1930 lines) against 12 tokens, 22 files to read (529 lines). What a command writes for Trax is counted on neither side.](/docs-images/one-change.svg)

Lines are one measure. The same patches also give the tokens each side changes, cut by a fixed rule
rather than any model's tokenizer, and the files someone has to read to find where the change goes:
the files touched and the hand-written files they name, as the shop was before the change. What a
command writes for Trax is shown apart and counted on neither side.
[The patches' README](https://github.com/TraxSharp/Trax/tree/main/Trax.Docs/tools/figures/changes)
says exactly how each number is counted.

| Change | Side | Lines +/- | Tokens +/- | Files touched | Files to read | Their lines | Their tokens | Written by a command |
|---|---|---|---|---|---|---|---|---|
| Returns close 30 days after the order | Plain | +140 -1 | +907 -0 | 4 | 23 | 1028 | 7014 |  |
|  | Trax | +91 -1 | +610 -0 | 5 | 18 | 762 | 5002 | 67 lines, 7 files |
| An optional gift message at checkout | Plain | +85 -11 | +589 -2 | 11 | 35 | 1899 | 13235 |  |
|  | Trax | +69 -5 | +542 -2 | 9 | 23 | 581 | 4201 | 341 lines, 10 files |
| A finance role that reads every order and return | Plain | +81 -11 | +474 -5 | 13 | 61 | 1893 | 12357 |  |
|  | Trax | +43 -2 | +269 -0 | 7 | 15 | 607 | 3789 | 16 lines, 3 files |
| Rename ChoosePayment to SetPayment | Plain | +18 -19 | +18 -18 | 9 | 35 | 1930 | 12835 |  |
|  | Trax | +6 -6 | +6 -6 | 4 | 22 | 526 | 3652 | 174 lines, 7 files |

**New here?** Read [Trax in five minutes](/docs/introduction): what Trax is for, in pictures, with
no code.

## Pick your way in

**Deciding whether Trax fits**

- [Trax in five minutes](/docs/introduction): the problem, the idea, and how the pieces fit.
- [What Trax does](/docs/what-trax-does): every capability on one page, and where each is taught.
- [Trax compared](/docs/reference/comparison): with Temporal, Durable Functions, Elsa, MassTransit, XState, Hangfire
  and Quartz.NET, and when each is the better fit.
- [Versioning and stability](/docs/reference/versioning): what a release may change, and what Trax runs on.
- [Leaving Trax](/docs/reference/leaving-trax): what you keep and what you rewrite if you stop using it.
- [Samples](/docs/samples): complete applications you can run.

**Building with it in .NET**

1. [Quick start](/docs/getting-started): one app from an empty folder, in-process to GraphQL.
2. [Trains and junctions](/docs/core/trains-and-junctions): what a train is and how it runs.
3. [Test a train](/docs/cross-cutting/test-a-train): with in-memory effects, no database.
4. [The Trax book](/docs/book): a whole shop, one feature per chapter.

**Putting AI agents to work on it**

- [Trax and AI agents](/docs/ai-agents): where Trax sits around an agent, and why its evidence is rerun.
- [Board](/docs/samples/board): scripted agents work tickets, and the server checks their evidence.
- [Train or machine](/docs/statemachine/train-or-machine): which one a piece of work needs.
- [State machines](/docs/statemachine): states, moves and the guarantees the server keeps.
- [Authorization rules](/docs/security/authorization-rules): nothing is served until a rule allows it.

**Running it in production**

- [Operations console](/docs/dashboard): finding, reading and requeuing runs.
- [How retries work](/docs/scheduler/how-retries-work): backoff, dead letters and requeues.
- [Deployment topologies](/docs/reference/deployment-topologies): one host, or a hub and workers.
- [A zero-downtime deploy on k3s](/docs/reference/a-zero-downtime-deploy-on-k3s): a private hub on a cluster, a
  release that drains and keeps serving, and one that rolls back.
- [Deploy a Trax app](/docs/reference/deploy-a-trax-app): one file, to compose, Kubernetes or AWS.
- [Troubleshooting](/docs/cross-cutting/troubleshooting): startup and runtime errors, verbatim.

The [Glossary](/docs/reference/glossary) gives every Trax name its plain meaning.

## Where to go

[How these docs are organised](/docs/about-these-docs) explains the four kinds of page below.

### Learn

- [The Trax book](/docs/book): build one shop from an empty folder to a deployed hub, workers and a
  React storefront, one feature per chapter.
- [Getting Started](/docs/getting-started): build a server with one train, record its runs in
  Postgres, schedule it, open the operations console and call it over GraphQL.
- [A zero-downtime deploy on k3s](/docs/reference/a-zero-downtime-deploy-on-k3s): take a new hub to k3s in a virtual
  machine and release it with no outage.

### Do

- [Set up the scheduler](/docs/scheduler/setup): install it, configure it, and schedule a train.
- [Run a job once, later](/docs/scheduler/delayed-jobs): delayed and one-off runs.
- [Handle dead letters](/docs/scheduler/dead-letters-and-cleanup): retry or acknowledge runs that
  ran out of retries.
- [Secure a GraphQL host](/docs/security/secure-a-graphql-host): authentication, authorization and hardening, end to
  end.
- [Add a domain data context](/docs/effect/effect-providers/domain-data-contexts): your own EF Core
  tables next to Trax's.
- [Debug with the log table](/docs/effect/debug-across-processes-with-the-log-table): follow a run across
  processes through `trax.log`.
- [Test your trains](/docs/cross-cutting/testing): unit and in-memory tests.
- [Author a state machine](/docs/statemachine/authoring): define one and serve it.

### Understand

- [Trax in five minutes](/docs/introduction): what Trax is for, in pictures.
- [What Trax does](/docs/what-trax-does): every capability, with where to learn and read about it.
- [Trains](/docs/core): trains, junctions, and how a chain runs.
- [Decisions](/docs/core/decisions): a branch in a chain as a typed question a rule or a model answers.
- [Semantic control flow](/docs/core/semantic-control-flow): a model judges, and the paths it can send a run
  down are the ones you declared.
- [Checkpoints and branches](/docs/core/checkpoints-and-branches): steps side by side, and resuming a
  failed run.
- [Recording runs](/docs/effect): what an effect is and how runs get recorded.
- [Calling a train by its input](/docs/mediator): the train bus, queued work and nested trains.
- [Scheduling](/docs/scheduler): manifests, the work queue, and how jobs are dispatched.
- [How retries work](/docs/scheduler/how-retries-work): backoff, dead letters and requeues.
- [Choosing where trains run](/docs/scheduler/remote-execution): in the host, on worker
  processes, over SQS or in Lambda.
- [The GraphQL API](/docs/api): trains as queries and mutations, and query models.
- [Persisted operations](/docs/api/persisted-operations): a server that runs only the documents you
  registered.
- [Operations console](/docs/dashboard): what an operator sees and can do.
- [State Machines](/docs/statemachine): snapshots and definitions, the guarantees, and the matching
  C# and TypeScript runtimes.
- [Train or machine](/docs/statemachine/train-or-machine): which one a piece of work needs.
- [Authorization](/docs/security/authorization-rules): where Trax checks who may run what.
- [Architecture guards](/docs/reference/architecture-guards): tests that keep an application in
  the shape Trax expects.
- [Deployment topologies](/docs/reference/deployment-topologies): the ways to split an application
  across processes, and the sample that runs each.
- [How a deploy works](/docs/reference/how-a-deploy-works): what each deploy target can and cannot do, and the
  order a cluster deploy runs in.
- [Deployment security](/docs/security/deployment-security): what each layer of a deployment keeps out, and what
  has been proved on real hosts.
- [Trax compared](/docs/reference/comparison): with Temporal, Durable Functions, Elsa, MassTransit, XState, Hangfire
  and Quartz.NET, and when each is the better fit.
- [Versioning and stability](/docs/reference/versioning): what a release may change, and what Trax runs on.

### Look up

- [SDK Reference](/docs/sdk-reference): every public type and method.
- [Packages](/docs/reference/packages): every package, what it is for, and which to install.
- [Glossary](/docs/reference/glossary): the names Trax uses.
- [CLI](/docs/reference/cli): the `trax` command, which scaffolds a project from a GraphQL schema or
  OpenAPI spec.
- [Troubleshooting](/docs/cross-cutting/troubleshooting): startup and runtime errors, verbatim, with
  the fix.
- [Schema migrations](/docs/reference/schema-migrations): what each release changes in the database.

### Upgrade and explore

- [Upgrading](/docs/migration-guides): the migration guides, newest first.
- [Samples](/docs/samples): complete applications, each proving one feature end to end.
