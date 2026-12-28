---
title: What Trax does
description: "A map of everything Trax does, one capability per row, with the book chapter that teaches it, the page that explains it and the package that ships it."
type: explanation
area: general
nav_order: 2
---

# What Trax does

Write how your app behaves in plain English. Trax runs it on a .NET server, and every client, in
any language, gets the same rules. This page is the map of everything that takes. If you have not
met Trax before, [Trax in five minutes](/docs/introduction) explains what it is for first, in
pictures.

Trax has two halves. A **machine** holds the rules: the states a process can be in, the moves
between them, who may make each one and the guards each must pass. You write it as scenarios with
a lexicon, the short glossary of what the scenarios' words mean, or as a C# class, and the server
checks every move against it. A **train** does the work behind a move or an endpoint, as a chain of
small steps called junctions. Everything else in Trax is a way to use a train. The database records
every run of it. The mediator, the scheduler and workers decide when and where it runs. The GraphQL
API and the operations console let a client or an operator call it and watch it. A machine runs
trains along the way. You write the train once, and each of these attaches to it without changing
it.

![Five callers run the same train: your code, a GraphQL client, the scheduler, a worker process and a state machine. Each run leaves a run record (when, how it ended, which step failed and why), and the operations console shows the records.](/docs-images/train-callers.svg)

The [Glossary](/docs/reference/glossary) gives each Trax name its plain equivalent. The tables
below list what Trax does, grouped the way [the book](/docs/book) teaches it, from the ground up:
the work first, then the rules around it. Each row names the
chapter that builds it in a real application, the page that explains it, and the package to
install ([Packages](/docs/reference/packages) has the full list).

## Write the work

| Capability | In plain words | Learn it | Understand it | Package |
|---|---|---|---|---|
| Trains and junctions | One operation as typed steps; a failing step stops the rest and the caller gets the exception. | [Chapter 1](/docs/book/an-order-is-a-train) | [Trains and junctions](/docs/core/trains-and-junctions) | `Trax.Core` |
| Memory | Each step's output is handed to later steps by its type, with no wiring code. | [1.6](/docs/book/an-order-is-a-train/the-train) | [Memory](/docs/core/memory) | `Trax.Core` |
| The startup chain check | A host whose chain can never run refuses to start, naming the step and the missing type. | [1.9](/docs/book/an-order-is-a-train/when-the-chain-does-not-fit) | [Startup chain check](/docs/core/startup-chain-check) | `Trax.Mediator` |
| Decisions | A branch in the chain is a typed question a decider answers: a rule, a lookup or a model. Answers can be recorded and replayed. | [Chapter 5](/docs/book/does-this-order-look-like-fraud) | [Decisions](/docs/core/decisions) | `Trax.Core` |
| Parallel steps and checkpoints | Steps that run side by side, and a saved point a failed run resumes after. | [Chapter 15](/docs/book/checks-in-parallel-and-resuming) | [Checkpoints and branches](/docs/core/checkpoints-and-branches) | `Trax.Core` |
| Testing | Test a step on its own, a train on in-memory storage, and the whole host as a client calls it. | [Chapter 2](/docs/book/testing-place-order) | [Testing](/docs/cross-cutting/testing) | `Trax.Effect.Data.InMemory` |

## Record every run

| Capability | In plain words | Learn it | Understand it | Package |
|---|---|---|---|---|
| The run record | Every run is a row: its input, output, timing, and the step and exception that failed it. | [Chapter 3](/docs/book/every-order-is-recorded) | [Trax.Effect](/docs/effect) | `Trax.Effect` and a data provider |
| Your own tables | Your application's EF Core data beside Trax's, in the same database. | [Chapter 4](/docs/book/the-shops-own-data) | [Domain data contexts](/docs/effect/effect-providers/domain-data-contexts) | `Trax.Effect.Data.Postgres` |
| Run events | Lifecycle hooks and junction events, pushed to other processes and to browsers. | [Chapter 10](/docs/book/failures-retries-and-dead-letters) | [How event broadcasting works](/docs/effect/how-event-broadcasting-works) | `Trax.Effect` |

## Run it when and where you need

| Capability | In plain words | Learn it | Understand it | Package |
|---|---|---|---|---|
| Calling a train by its input | Run a train by handing over its input, without referencing the class. | [Chapter 2](/docs/book/testing-place-order) | [Mediator](/docs/mediator) | `Trax.Mediator` |
| Queued work | Ask for a run now and let it start when there is room under the scheduler's caps. | [Chapter 11](/docs/book/a-separate-worker) | [Queued work](/docs/mediator/queued-work) | `Trax.Mediator` |
| Schedules | Cron, intervals, one-off delays, and trains that run after another succeeds. | [Chapter 9](/docs/book/scheduled-work) | [Scheduling](/docs/scheduler) | `Trax.Scheduler` |
| Retries and dead letters | Retry with backoff, then park the run for an operator to requeue or acknowledge. | [Chapter 10](/docs/book/failures-retries-and-dead-letters) | [How retries work](/docs/scheduler/how-retries-work) | `Trax.Scheduler` |
| Workers | Run the same trains in other processes, over HTTP, SQS or AWS Lambda, and recover a run whose worker died. | [Chapter 11](/docs/book/a-separate-worker) | [Deployment topologies](/docs/reference/deployment-topologies) | `Trax.Scheduler` |

## Serve it

| Capability | In plain words | Learn it | Understand it | Package |
|---|---|---|---|---|
| Authorization | Nothing is served until a rule says who may call it; an unguarded train stops the host. | [Chapter 6](/docs/book/customers-and-staff) | [Authorization rules](/docs/security/authorization-rules) | `Trax.Effect` (the attributes), `Trax.Api.Auth` (sign-in) |
| GraphQL | Trains become typed queries and mutations, and query models become filterable queries. | [Chapter 7](/docs/book/serve-it-over-graphql) | [The GraphQL API](/docs/api) | `Trax.Api.GraphQL` |
| The operations console | Every run, schedule, dead letter and machine in one place, with requeue and cancel. | [Chapter 8](/docs/book/the-operations-console) | [Operations console](/docs/dashboard) | `Trax.Api.Dashboard` |
| Generated clients | A typed TypeScript client generated from the documents your frontend writes. | [Chapter 17](/docs/book/a-generated-client) | [Trax CLI](/docs/reference/cli) | the `trax` tool |
| Persisted operations | The server runs only the GraphQL documents you registered and refuses the rest. | [Chapter 19](/docs/book/require-persisted-operations) | [Persisted operations](/docs/api/persisted-operations) | `Trax.Api.GraphQL.PersistedOperations` |

## Walk a user through a process

| Capability | In plain words | Learn it | Understand it | Package |
|---|---|---|---|---|
| Machines from features | The rules written as scenarios and a lexicon; Trax derives the states, moves, guards, access and views, serves them, and runs the scenarios as the machine's tests. | [Chapter 14](/docs/book/returns-are-written-as-features), [Chapter 16](/docs/book/refunding-a-return) | [Write machines as features](/docs/statemachine/write-machines-as-features), [How features become machines](/docs/statemachine/how-features-become-machines) | the `trax` tool, `Trax.StateMachine` |
| State machines | A long-lived flow (a checkout, a form) as named states the server and the browser agree on. | [Chapter 12](/docs/book/checkout-is-a-state-machine) | [State machines](/docs/statemachine) | `Trax.StateMachine` |
| A machine runs a train | A state starts a train and moves on with its result. | [Chapter 13](/docs/book/the-machine-places-the-order) | [Train or machine](/docs/statemachine/train-or-machine) | `Trax.StateMachine` |
| The browser twin | The same machine in TypeScript, so the browser predicts each move before the server confirms it. | [Chapter 18](/docs/book/checkout-in-the-browser) | [State machines](/docs/statemachine) | `@traxsharp/state-machine` |
| Staff and agents | Named roles read every owner's instances and make only the moves the features grant them, each one recorded. | [Chapter 21](/docs/book/staff-decide-returns), [Chapter 22](/docs/book/a-support-agent) | [Lexicon](/docs/reference/lexicon) | `Trax.StateMachine` |
| Live views | A page is pushed the view it shows whenever a write changes what that person may see. | [Chapter 21](/docs/book/staff-decide-returns) | [Views](/docs/sdk-reference/graphql-api/views) | `Trax.Api` |

## Ship it

| Capability | In plain words | Learn it | Understand it | Package |
|---|---|---|---|---|
| Deployment | One host, or a hub and workers against one Postgres and RabbitMQ, with health checks. | [Chapter 20](/docs/book/deploy) | [Deployment topologies](/docs/reference/deployment-topologies) | |
| Run anywhere Kubernetes runs | One file deploys the app to a compose stack, one host under systemd, any Kubernetes cluster or AWS, built from what each process reports it needs. | [Chapter 20](/docs/book/deploy), [A zero-downtime deploy on k3s](/docs/reference/a-zero-downtime-deploy-on-k3s) | [How a deploy works](/docs/reference/how-a-deploy-works) | the `trax` tool |
| Releases with no outage | Every release drains the running hosts first; on a cluster or ECS the new hub starts beside the old one, and a release that cannot start is rolled back. | [Chapter 20](/docs/book/deploy), [A zero-downtime deploy on k3s](/docs/reference/a-zero-downtime-deploy-on-k3s) | [Drain before a deploy](/docs/reference/drain-before-a-deploy) | the `trax` tool, `Trax.Effect` |
| A locked-down deployment | On compose and Kubernetes, every container hardened and in a user namespace, the app's pods closed to the rest of the cluster, nothing published, and each service held to the domains it names. | [Deploy a Trax app](/docs/reference/deploy-a-trax-app) | [Deployment security](/docs/security/deployment-security) | the `trax` tool, the egress image |
| Private access on a tailnet | The hub reachable only from your tailnet's devices, signing people in by their tailnet login. | [Exposed on a tailnet](/docs/reference/cli#exposed-on-a-tailnet) | [Tailnet sign-in](/docs/security/tailnet-sign-in) | `Trax.Api.Auth.Tailscale` |
| Architecture guards | Tests your build runs to keep trains, junctions and registrations in the shape Trax expects. | [Chapter 2](/docs/book/testing-place-order) | [Architecture guards](/docs/reference/architecture-guards) | `Trax.Core.Testing` |

## SDK Reference

> [ServiceTrain](/docs/sdk-reference/trains-and-junctions/service-train) | [AddMediator](/docs/sdk-reference/configuration/add-mediator) | [AddScheduler](/docs/sdk-reference/scheduler-api/add-scheduler) | [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql)
