---
title: Check outbound queries against a schema snapshot
description: "Check every outbound GraphQL document against a checked-in SDL file when its Trax.Client code is generated, and again in CI, with no server running."
type: how-to
area: api
nav_order: 30
---

# Check outbound queries against a schema snapshot

`trax client --schema` checks every document against the server's schema before it writes the
[Trax.Client](/docs/sdk-reference/client-api/dotnet-client) code that sends it. With a checked-in SDL file as the
schema, the same check runs on a developer's machine and in CI without reaching the server, which matters against a
Trax server outside Development: it refuses introspection unless its host admits the caller.

> **Obsolete.** `Trax.Api.GraphQL.Client` checked queries when the host started instead, through
> [UseFileSchema](/docs/sdk-reference/graphql-client/trax-graphql-client-builder) and
> [UseStartupValidation](/docs/sdk-reference/graphql-client/use-startup-validation) on `AddTraxGraphQLClient`. That
> registration and the executor it hands out are obsolete and removed at the next major.

## 1. Check in the schema

Save the server's schema as SDL in the client's repository, for example `Schemas/players.graphql`, beside the
documents written against it (`ops/*.graphql`).

## 2. Generate the client from it

```bash
trax client --schema Schemas/players.graphql --documents 'ops/*.graphql' --out Players
```

A document that selects a field the schema lacks, passes an argument it does not take, or declares a variable of the
wrong type is refused, every refusal is reported at once, and nothing is written. Commit the generated files.

## 3. Check it in CI

```bash
trax client --schema Schemas/players.graphql --documents 'ops/*.graphql' --out Players --check
```

`--check` writes nothing and exits 1 when the committed client is not what the schema and the documents generate,
naming each file, so a document edited without regenerating, or a schema refreshed under documents it no longer
accepts, fails the build. It needs no server.

## 4. Keep the snapshot current

The check only proves the documents match the file. Refresh it whenever the server's schema changes, for example in
a scheduled job that fetches the schema from a non-production server and fails on a difference, so "the documents
match" and "the snapshot is current" are two separate signals.

## See also

- [Call another GraphQL server](/docs/api/call-another-graphql-server)
- [A schema the app does not host](/docs/reference/cli#a-schema-the-app-does-not-host)

## SDK Reference

> [TraxClient](/docs/sdk-reference/client-api/dotnet-client)
