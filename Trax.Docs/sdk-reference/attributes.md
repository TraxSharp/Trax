---
title: Attributes
description: "Index of every attribute Trax reads, grouped by what they govern, with the package each one ships in."
type: landing
area: trains
parent: SDK Reference
has_children: true
nav_order: 2
---

# Attributes

Most attributes Trax reads ship in the Trax.Effect package, in the `Trax.Effect.Attributes` namespace, so a train library can carry them without referencing the API, scheduler or GraphQL packages that act on them. The rest ship beside the code that reads them:

| Attribute | Package | Namespace |
|-----------|---------|-----------|
| `Asks` | Trax.Core | `Trax.Core.Decisions` |
| `TraxSandbox` | Trax.Scheduler | `Trax.Scheduler.Services.Sandbox` |
| `GraphQLClient` | Trax.Api.GraphQL.Client | `Trax.Api.GraphQL.Client` |
| `TraxOutboundQuery` | Trax.Api.GraphQL.Client.Trax | `Trax.Api.GraphQL.Client.Trax` |
| `LeavesStuckRuns` | Trax.Effect.Data.Testing | `Trax.Effect.Data.Testing` |

The GraphQL exposure attributes are documented with the GraphQL API.

## Authorization

| Attribute | Targets | Description |
|-----------|---------|-------------|
| [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize) | Class, interface, method | Requires an authenticated caller, a policy, or a role. Policies AND, roles OR. |
| [TraxAllowAnonymous](/docs/sdk-reference/attributes/trax-allow-anonymous) | Class, interface, method | Declares a GraphQL-exposed surface intentionally public |
| [TraxAuthorization](/docs/sdk-reference/attributes/trax-authorization) | | Reads the two attributes above off a type or method |

## Data

| Attribute | Targets | Description |
|-----------|---------|-------------|
| [TraxSensitive](/docs/sdk-reference/attributes/trax-sensitive) | Property, field, parameter, enum, class, struct | Masks a value in the stored input and output, junction logs and lifecycle hooks; withholds a question's answers |

## Decisions

| Attribute | Targets | Description |
|-----------|---------|-------------|
| [Asks](/docs/sdk-reference/train-methods/decide) | Enum, class, struct | The question a choice, scale or yes/no type asks, written once on the type (in Trax.Core) |

## Execution

| Attribute | Targets | Description |
|-----------|---------|-------------|
| [TraxRemote](/docs/sdk-reference/attributes/trax-remote) | Class | Sends the train's queued runs to the first remote submitter |
| [TraxSandbox](/docs/sdk-reference/attributes/trax-sandbox) | Class | Declares the train runs in a sandbox of its own, with its profile and limits (in Trax.Scheduler) |
| [TraxConfined](/docs/sdk-reference/attributes/trax-confined) | Class | The base of an attribute that lets a train run only in processes that registered a given service |
| [TraxConcurrencyLimit](/docs/sdk-reference/mediator-api/concurrency-limiting#attribute) | Class | Caps concurrent direct runs of the train |
| [Inject](/docs/sdk-reference/attributes/inject) | Property | Property injection for `ServiceTrain`'s own framework services |

## GraphQL exposure

| Attribute | Targets | Description |
|-----------|---------|-------------|
| [TraxQuery / TraxMutation](/docs/sdk-reference/graphql-api/trax-graphql-attribute) | Class | Exposes a train as a GraphQL query or mutation |
| [TraxBroadcast](/docs/sdk-reference/graphql-api/trax-broadcast-attribute) | Class | Publishes the train's lifecycle events to GraphQL subscriptions |
| [TraxQueryModel](/docs/sdk-reference/graphql-api/query-models) | Class | Exposes an EF entity as a paged, filterable GraphQL query |
| [TraxMachine](/docs/sdk-reference/statemachine-api/add-state-machines) | Class | Serves a state machine through its own typed operations |
| [TraxRunProgress](/docs/sdk-reference/graphql-api/run-progress) | Class | Lets the caller who started a run follow it step by step through `runProgress` |

## GraphQL clients

| Attribute | Targets | Description |
|-----------|---------|-------------|
| [GraphQLClient](/docs/sdk-reference/graphql-client/graphql-client-attribute) | Class | Names the keyed GraphQL client a request type is validated against (in Trax.Api.GraphQL.Client) |
| [TraxOutboundQuery](/docs/sdk-reference/graphql-client/trax-outbound-query-attribute) | Class | Marks a request as an outbound dependency on a named external endpoint; metadata only (in Trax.Api.GraphQL.Client.Trax) |

## Testing

| Attribute | Targets | Description |
|-----------|---------|-------------|
| [LeavesStuckRuns](/docs/sdk-reference/testing/effect-data-testing) | Class, method | Marks a test or fixture that leaves the database inconsistent on purpose, so teardown skips `TraxInvariants` (in Trax.Effect.Data.Testing) |
