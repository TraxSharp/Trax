---
title: Home
description: "Trax .NET documentation home: what Trax is, and where to go to learn it, get a task done, understand how it works, or look something up."
type: landing
area: general
nav_order: 1
---

# Trax .NET

Write how your app behaves in plain English. Trax runs it on a .NET server, and every client, in
any language, gets the same rules.

The rules are scenarios: short Given/When/Then examples of what happens, with a lexicon, the short
glossary of what the scenarios' words mean. The same rules can be a C# class instead. Either way the
server checks every move a client sends, against the state, who is asking and the guards you wrote,
and refuses a bad one with the reason you gave. The work behind a move is a train, a chain of small
steps that Trax records, retries and schedules in your own database. Trax is MIT licensed and
targets .NET 10.

**New here?** Read [Trax in five minutes](/docs/introduction), in pictures with a short example of
each way to write the rules, then do the [Quick start](/docs/getting-started): write a scenario,
serve it, and add the train behind it.

One scenario reaches everyone who works on the app:

![One scenario from the returns feature: when Ada sends a return that has no reason, she is told 'Say why you are sending it back.' and her return is still a draft. Each of six people takes words from it and gets one thing back. Product: has no reason becomes the rule that a return goes from Not sent to Being checked only with a reason. Frontend: the message, under the Reason field. QA: the scenario's name, as a passing test. Security: sends becomes who may send a return, customers and the support agent. Operations: is still a draft is the return's status in the console, Not sent. AI agents: an agent that sends it gets the same message.](/docs-images/one-sentence.svg)

## Pick your way in

**Deciding whether Trax fits**

- [Trax in five minutes](/docs/introduction): the problem, the idea, and how the pieces fit.
- [What Trax does](/docs/what-trax-does): every capability on one page, and where each is taught.
- [With Trax and without](/docs/reference/with-trax-and-without): the book's shop written twice, and what
  four changes cost on each side.
- [Trax compared](/docs/reference/comparison): with Temporal, Durable Functions, Elsa, MassTransit, XState, Hangfire
  and Quartz.NET, and when each is the better fit.
- [Versioning and stability](/docs/reference/versioning): what a release may change, and what Trax runs on.
- [Leaving Trax](/docs/reference/leaving-trax): what you keep and what you rewrite if you stop using it.
- [Samples](/docs/samples): complete applications you can run.

**Building with it in .NET**

1. [Quick start](/docs/getting-started): a scenario served from an empty folder, then the train
   behind it, in one sitting.
2. [The Trax book](/docs/book): the fundamentals, from the ground up. It builds the shop on the
   homepage one rung at a time, starting from a single train.
3. [Returns are written as features](/docs/book/returns-are-written-as-features): the book's
   chapter on scenarios, and [Write machines as features](/docs/statemachine/write-machines-as-features)
   for every lexicon line and command.
4. [Trains and junctions](/docs/core/trains-and-junctions): what a train is and how it runs.
5. [Test a train](/docs/cross-cutting/test-a-train): with in-memory effects, no database.

**Putting AI agents to work on it**

- [Trax and AI agents](/docs/ai-agents): where Trax sits around an agent, and why its evidence is rerun.
- [A support agent](/docs/book/a-support-agent): the book's agent fills in and sends customers'
  returns, held to the scenarios people are.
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

## The same shop, written twice

The book's shop is written twice with the same behaviour and the same tests, once
[with Trax](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples/book/Shopfront) and once
[by hand in plain ASP.NET Core](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples/book/ShopfrontPlain),
and CI builds and tests both. By hand it takes 9356 lines. With Trax it takes 5022:

![The book's shop, written twice and counted with wc -l, feature by feature, plain ASP.NET Core against Trax. Checkout: 545 against 249. Placing an order: 580 against 453. Returns: 992 against 352. Refunds: 324 against 295. Fulfilment: 341 against 240. Scheduled work: 811 against 243. Runs and failures: 649 against 54. Data, sign-in, hosts: 1192 against 463. Pages: 319 against 317. Calls from the page: 557 against 34. Tests: 3046 against 2322. In all, 9356 lines against 5022. Trax also writes 3428 lines for you, the TypeScript client, its schema, the tests' C# client and the migration, counted on neither side.](/docs-images/with-and-without.svg)

The same four changes were made to both, each from the same starting point. Each takes fewer lines
with Trax:

![What one change costs in the book's shop, written twice, plain ASP.NET Core against Trax: lines added and removed by hand, then the tokens they change and the files read to find where the change goes. Returns close 30 days after the order: 141 lines in 4 files against 92 lines in 5 files; 907 tokens, 23 files to read (1028 lines) against 610 tokens, 18 files to read (762 lines). An optional gift message at checkout: 96 lines in 11 files against 74 lines in 9 files; 591 tokens, 35 files to read (1899 lines) against 544 tokens, 23 files to read (581 lines). A finance role that reads every order and return: 92 lines in 13 files against 45 lines in 7 files; 479 tokens, 61 files to read (1893 lines) against 269 tokens, 15 files to read (607 lines). Rename ChoosePayment to SetPayment: 37 lines in 9 files against 12 lines in 4 files; 36 tokens, 35 files to read (1930 lines) against 12 tokens, 22 files to read (526 lines). What a command writes for Trax is counted on neither side.](/docs-images/one-change.svg)

[With Trax and without](/docs/reference/with-trax-and-without) has the numbers behind both figures:
how lines, tokens and files to read are counted, and the patches.

## Where to go

[How these docs are organised](/docs/about-these-docs) explains the four kinds of page below.

### Learn

- [Quick start](/docs/getting-started): write a scenario and a lexicon, serve them, send a move and
  see it refused with the guard's message, then add the train behind it.
- [The Trax book](/docs/book): build one shop from an empty folder to a deployed hub, workers, a
  React storefront, a staff page and a support agent, one rung per chapter.
- [Returns are written as features](/docs/book/returns-are-written-as-features): the book's chapter
  that writes a machine as scenarios and serves it.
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
- [Write machines as features](/docs/statemachine/write-machines-as-features): scenarios and a lexicon,
  derived and served.
- [Author a state machine](/docs/statemachine/authoring): define one in C# and serve it.

### Understand

- [Trax in five minutes](/docs/introduction): what Trax is for, in pictures.
- [With Trax and without](/docs/reference/with-trax-and-without): the book's shop written twice, and how
  each number is counted.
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
- [How features become machines](/docs/statemachine/how-features-become-machines): each lexicon line
  and step, followed to the machine, its access and its GraphQL fields.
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
