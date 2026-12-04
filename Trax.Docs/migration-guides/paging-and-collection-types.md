---
title: Adapt to the 1.72.0 paging and collection-type changes
description: "Upgrade steps for Trax 1.72.0 and the release after it: TraxPaging, the page-start error code, interface-typed collections and nullable members."
type: how-to
area: upgrading
parent: Upgrading
nav_order: 0
---

# Adapt to the 1.72.0 paging and collection-type changes

Applies from: Trax 1.72.0, except [The release after 1.72.0](#the-release-after-1720), which applies from the
first Trax release after 1.72.0.

Trax 1.72.0 built every package under the [Trax.Analyzers](/docs/reference/analyzers) profile, which retyped some
public collections to interfaces, made some members nullable and sealed some builders, and it gave query models a
paging style in place of a flag. Most code compiles unchanged. The sections below are what does not, and what
behaves differently.

## Trax 1.72.0

### `TraxQueryModelAttribute.Paging` is a `TraxPaging`

`Paging` was a `bool`, `true` by default. It is now a [`TraxPaging`](/docs/sdk-reference/graphql-api/query-models#paging),
`Default` by default, and `Paging = false` no longer compiles:

| Before | After |
|---|---|
| `[TraxQueryModel(Paging = false)]` | `[TraxQueryModel(Paging = TraxPaging.None)]` |
| `[TraxQueryModel(Paging = true)]`, or nothing | `[TraxQueryModel]`, or `Paging = TraxPaging.Cursor` to keep cursor paging whatever the host's default |

`Default` is cursor paging unless the host calls `DefaultPaging(...)` on its GraphQL builder, so a model that set
nothing serves the same connection as before. `TraxPaging.Offset` is new: `skip` and `take` in, a collection segment
out. `QueryModelRegistration.Paging` is a `TraxPaging` too.

1.72.0 refused an offset page whose `skip` was above `MaxOffsetSkip` with the error code `TRAX_OFFSET_SKIP_LIMIT`. The
release after it uses another code; see below.

### Collections typed as interfaces

Public members that exposed a concrete `List<T>`, `Dictionary<TKey, TValue>` or `HashSet<T>` now expose an interface.
Code that only reads them compiles unchanged. Code that assigns a concrete collection to them still compiles; code
that reads one into a `List<T>` variable, or calls a `List<T>`-only method on it, does not.

| Member | Was | Now |
|---|---|---|
| `ITrainRegistry.InputTypeToTrain` | `Dictionary<Type, Type>` | `IReadOnlyDictionary<Type, Type>` |
| `ManifestOptions.Exclusions` | `List<Exclusion>` | `IList<Exclusion>` |
| `Manifest.GetExclusions()`, `Manifest.SetExclusions(...)` | `List<Exclusion>` | `IList<Exclusion>` |
| `Exclusion.Dates`, `Exclusion.DaysOfWeek` | `List<DateOnly>?`, `List<DayOfWeek>?` | `IReadOnlyList<DateOnly>?`, `IReadOnlyList<DayOfWeek>?` |
| `AddDataContextLogging(..., blacklist)` | `List<string>?` | `IReadOnlyList<string>?` |
| `IDataContextLoggingProviderConfiguration.Blacklist`, `DataContextLoggingProviderConfiguration.Blacklist` | `List<string>` | `IReadOnlyList<string>` |
| `DataContextLogger`'s constructor | `HashSet<string>`, `List<Regex>` | `IReadOnlyCollection<string>`, `IReadOnlyList<Regex>` |
| `TraxBuilder.ContributedMediatorAssemblies` | `List<Assembly>` | `IList<Assembly>` |
| `TraxBuilder.AddHostLabels(labels)`, `TraxHostInfo.Labels` | `Dictionary<string, string>` | `IReadOnlyDictionary<string, string>` |

Where code needs a list it can change, copy it: `manifestOptions.Exclusions.ToList()`, or
`new Dictionary<Type, Type>(registry.InputTypeToTrain)`.

### Members that may be null

These navigations and options were declared non-nullable and could be null at run time. They now say so, and nullable
code gets a warning (an error under `-warnaserror`) where it dereferences one without a test:

| Member | Null when |
|---|---|
| `Metadata.Parent` | the run has no parent, or it was not loaded |
| `Metadata.Children`, `Metadata.Logs` | the navigation was not loaded |
| `Log.Metadata` | the navigation was not loaded |
| `Manifest.ManifestGroup` | the navigation was not loaded |
| `LambdaRunOptions.FunctionName`, `LambdaWorkerOptions.FunctionName`, `SqsWorkerOptions.QueueUrl`, `RemoteRunOptions.BaseUrl`, `RemoteWorkerOptions.BaseUrl` | the option was not set |

Test for null, or `Include` the navigation in the query that loads the row.

A string member of a Trax model that is required in the database but was never set reads as `""` rather than
`null` until it is set. EF still writes the null, so saving such a row is refused as before. Code that tested one of
these for `null` to mean "not set" tests for `""` (`string.IsNullOrEmpty`) instead.

### Sealed classes

`BroadcasterBuilder`, `TraxBuilderWithEffects`, `SignalRSinkOptions`, `TraxTrainEventHubOptions`,
`TraxBuilderWithMediator`, `TraxMediatorBuilder`, `GraphQLConfiguration`, `TraxFilterBuilder` and
`Monad<TInput, TReturn>` are sealed. None has a public constructor, so only a class deriving from one breaks; use the
builder methods instead.

### The migrators write nothing to the console

`DatabaseMigrator.Migrate` (Postgres and SQLite) no longer writes to standard output. `Migrate(connectionString)`
reports nothing and still throws the failure. To see each rerun and the failure, call
[`Migrate(connectionString, logger)`](/docs/sdk-reference/configuration/database-migrator) with an `ILogger`.

### A registered `TimeProvider` drives Trax's clock

Trax's services read the time from the `TimeProvider` in the container, which `AddTrax` registers as
`TimeProvider.System` only when the host has not registered one. A host that registers its own `TimeProvider`, such as
a `FakeTimeProvider` in a test, now moves run times, heartbeats, the work queue, checkpoints and shadow decider waits
with it. See [AddTrax](/docs/sdk-reference/configuration/add-trax#registered-services).

## The release after 1.72.0

### A page may start at most `MaxOffsetSkip` rows in, and the error code changed

A paged [query model](/docs/sdk-reference/graphql-api/query-models#paging) refuses a page that starts more than
`MaxOffsetSkip` rows in (10,000 unless the host sets it with `MaxOffsetSkip(...)` on the GraphQL builder):

| Request | 1.72.0 | After |
|---|---|---|
| Offset model, `skip` above `MaxOffsetSkip` | refused, `TRAX_OFFSET_SKIP_LIMIT`, message `skip is n; this field accepts at most m.` | refused, `TRAX_SKIP_TOO_DEEP`, message `A page may start at most m rows in. Narrow the query with where or order instead.`, and `extensions.maxSkip` |
| Cursor model, an `after` or `before` cursor naming a row past `MaxOffsetSkip` | served | refused, `TRAX_SKIP_TOO_DEEP`, as above |
| Offset model, a negative `skip` or `take` | not checked by Trax | refused, `TRAX_INVALID_PAGE` |

`TRAX_SKIP_TOO_DEEP` is the code the operations reads already use for a deep `skip`, with the same `extensions.maxSkip`.
A client that matched `TRAX_OFFSET_SKIP_LIMIT` matches `TRAX_SKIP_TOO_DEEP` instead. A client that pages a cursor
model past `MaxOffsetSkip` rows narrows the query with `where`, or the host raises `MaxOffsetSkip`.
[Error codes](/docs/sdk-reference/graphql-api/error-codes#request-errors) lists both codes.
