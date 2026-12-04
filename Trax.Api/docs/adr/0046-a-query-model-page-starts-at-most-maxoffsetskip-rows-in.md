---
authors: [Theauxm]
areas: [graphql]
status: accepted
---

# A query model page starts at most MaxOffsetSkip rows in, by skip or by cursor

A paged `[TraxQueryModel]` field refuses a page that starts more than `MaxOffsetSkip` rows in
(10,000 by default, set on the GraphQL builder). On an offset field the start is `skip`; on a
cursor field it is the row an `after` or `before` cursor names, since HotChocolate's queryable
cursor is a row index. `last` without a `before` cursor counts the page back from the end of
the set, so where it starts depends on how many rows match; it is refused outright rather than
counted first. All three are refused with `TRAX_SKIP_TOO_DEEP` and `extensions.maxSkip`, the
code and shape the operations surface uses ([0017](./0017-an-operations-page-is-at-most-500-rows.md)),
before the paging middleware builds a query. A negative `skip` or `take` on an offset field is
refused with `TRAX_INVALID_PAGE`. Page size is left to HotChocolate: 10 rows when the size is
omitted, and a size over 50 refused with `HC0051`.

A model has one paging style. The host picks the style for models that leave it at
`TraxPaging.Default` with `DefaultPaging(...)`, which is `Cursor` when unset.

## Status

**Accepted.**

## Considered options

**Clamping instead of refusing.** Rejected for the same reason 0017 gives for `skip`: a clamped
start serves a different page from the one asked for, as if it were the right one. A negative
`skip` or `take` is refused rather than read as 0 because providers disagree about what it
means: SQLite reads `LIMIT -1` as no limit, so the page would bypass the page-size cap, and
Postgres fails the statement. The operations surface clamps negatives (0017) because its reads
go through the Scheduler's service, which does; query models go straight to the consumer's
provider, so the refusal is the only answer that is the same everywhere.

**Capping only `skip`.** Rejected. A cursor field reaches the same depth through a cursor, and
cursor paging is the default, so a cap on offset fields alone would leave the cheaper-to-reach
path open.

**Keyset cursors for cursor fields.** Not taken here. They would make depth free on cursor
fields, but need a stable unique order per model, and change every cursor a client holds. The
cap leaves the cursor format unchanged.

**Both styles on one model.** Rejected: two fields per model, or one field whose shape depends on
its arguments, for a migration that two deployments already cover.

**Counting before serving `last` without `before`.** Not taken. It would serve the end of a set
smaller than the cap, but costs a count on every such request and races with writes between the
count and the page. Reversing the order and asking for `first` reads the same rows.

## Consequences

`MaxOffsetSkip` bounds cursor fields too, though its name says offset. A host that pages a cursor
field past 10,000 rows has to raise it or narrow the query with `where`.

The guard reads HotChocolate's cursor format (base64 of the index's digits). A HotChocolate
upgrade that changes it makes every cursor unreadable to the guard, which then lets it through to
HotChocolate; the cursor tests read a real cursor from HotChocolate and fail if that happens.
`last` is the exception: with an unreadable `before` it is refused, so such an upgrade refuses
backward paging instead of letting it through.

## Exemplars

- `QueryModelPageBounds` in `Trax.Api.GraphQL/TypeModules` is the guard;
  `QueryModelTypeModule.UsePagingStyle` registers it ahead of each paging middleware.
- `QueryModelPagingTests` (on SQLite, counting the commands EF sends) pins that a deep `skip`, a
  deep `after` or `before` cursor, a forged cursor, `last` without `before` and a negative `skip` or `take` are refused with
  no query sent, and that `skip` at the cap and `take: 0` are served.

## Changelog

- **2026-12-04**: `last` without a `before` cursor is refused, since the page it names may start past the cap.
- **2026-11-23**: Recorded.
