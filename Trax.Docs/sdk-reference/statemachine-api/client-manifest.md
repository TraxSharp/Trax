---
title: Client manifest
description: "Reference for the client manifest a host exports for trax client: RunTraxAsync, --trax-export-client, ClientManifest and its startup checks."
type: reference
area: machines
parent: State Machine API
grand_parent: SDK Reference
nav_order: 16
package: Trax.StateMachine
namespace: Trax.StateMachine
source:
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ClientManifest.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ClientManifestMachine.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ClientManifestTrain.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ClientManifestQueryModel.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ClientManifestArgument.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ClientManifestDocument.cs
  - Trax.StateMachine/dotnet/src/Trax.StateMachine/ClientManifestRequirement.cs
  - Trax.Effect/src/Trax.Effect/Configuration/ClientExport/TraxClientExport.cs
  - Trax.Effect/src/Trax.Effect/Configuration/ClientExport/ClientExportFlag.cs
  - Trax.Effect/src/Trax.Effect/Configuration/ClientExport/ClientExportServeGate.cs
  - Trax.Effect/src/Trax.Effect/Configuration/ClientExport/ITraxStartupCheck.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Extensions/TraxClientManifestExtensions.cs
---

# Client manifest

A host exports one JSON file that `trax client` reads to generate a frontend's client: every persisted document a
client may send, by id, each exposed machine's IR, and the GraphQL types those documents reach. The host writes it
with the code that registers its documents, so every id in it is one the host serves. The CLI reads only the file, so
a frontend's build needs no running server, no database and no credential, and Trax.Cli never references Trax.Api.

## Members

Three namespaces: `ClientManifest` and its records are in `Trax.StateMachine`; `TraxClientExport` and
`ITraxStartupCheck` in `Trax.Effect.Configuration.ClientExport`; `RunTraxAsync` in
`Trax.Api.GraphQL.PersistedOperations.Extensions`.

| Member | Description |
| --- | --- |
| `app.RunTraxAsync(string[]? args = null)` | Runs the host as `app.RunAsync()` does, unless the process was started with `--trax-migrate` (it migrates and exits, see [TraxMigrate](/docs/sdk-reference/configuration/trax-migrate)), `--trax-export-deploy <path>` (it writes the deploy manifest and exits, see [DeployManifest](/docs/sdk-reference/configuration/deploy-manifest)) or `--trax-export-client <path>`: then it runs the host's startup checks, writes the manifest to the path and returns without serving. `args` defaults to the process's command line. In `Trax.Api.GraphQL.PersistedOperations.Extensions`. |
| `TraxClientExport.Argument` | `--trax-export-client`. It takes the path next (`--trax-export-client out/client.json`) or after `=`. |
| `TraxClientExport.Requested`, `TraxClientExport.Path` | Whether, and where to, the process was started to export, read from its command line when first used. `UsePostgres` and `UseSqlite` skip their migration when it is set; a host skips its own seeding the same way. The argument without a path throws an `ArgumentException` that says so where it is read. |
| `TraxClientExport.PathIn(IReadOnlyList<string> args)` | The path `args` name after the argument, or null. The argument without a path throws. |
| `ITraxStartupCheck` | Marks a hosted service that only checks configuration and the host's own types at startup and refuses a host that is wrong. An export runs every one of these and no other hosted service. Trax's own startup validators carry it, except the two that read the database or call a remote schema. |
| `ClientManifest` | The file's content: `Format`, `Machines`, `Trains`, `QueryModels`, `FilterInputs`, `Progress`, `Views`, `ViewPushes` and `Types`. `FilterInputs` names the types in `Types` that are filter or sort inputs, which a client document writes in its text rather than passing as a variable. `Progress` holds the [`runProgress`](/docs/sdk-reference/graphql-api/run-progress) query's and subscription's documents, and is empty when no train lets its starter follow it. `Views` holds the document of each view a host serves from features, its `Operation` the view's field under `views`, and is empty when the host serves none. `ViewPushes` holds each view's push document (`<view>ViewChanged`), its `Operation` the same field. `ClientManifest.Write(manifest)` gives its text, `ClientManifest.Read(text)` reads it. `ClientManifest.CurrentFormat` is the format this version writes and reads. |
| `ClientManifestMachine` | One exposed machine: `Id`, `IrHash`, `Ir` and its `Documents`. `Requires` is null: each event's own rule applies. `IrText()` gives the IR as canonical JSON, the bytes `IrHash` is the SHA-256 of. |
| `ClientManifestTrain` | One exposed train: its `Field`, `Root`, `Namespace`, `Answer` (the field's type as SDL writes it), `Arguments`, `Requires`, and `Progress`, whether it carries `[TraxRunProgress]`. It carries no document: a frontend reaches a train through a [client document](/docs/api/fetch-only-what-a-component-needs) it writes. |
| `ClientManifestQueryModel` | One query model, a field under `discover`: its `Field`, `Namespace`, `Answer` (a connection when the model is cursor-paged, a collection segment when it is offset-paged, a list otherwise), `Arguments` (`first`, `after`, `last`, `before` for cursor paging or `skip`, `take` for offset paging, then `where`, `order`, as the model turns them on) and `Requires`, what its entity's attributes ask of a caller. |
| `ClientManifestArgument` | One argument of a train's field: its `Name`, its `Type` as SDL writes it (`StartRunInput!`), and its `Default` as GraphQL writes it, or null. |
| `ClientManifestDocument` | One persisted document: the `Id` a client sends, its `Operation` and its `Document` text. |
| `ClientManifestRequirement` | What a caller needs, as the train's attributes declare it: `Anonymous` (`[TraxAllowAnonymous]`), `RoleSets` (one per attribute naming roles; the caller holds a role of every set) and `Policies` (each of them). The server enforces it either way. |

## Behavior

- **Nothing runs but the checks.** The export resolves the schema and runs every `ITraxStartupCheck` before it
  writes, so a configuration production refuses fails the export too. No other hosted service starts: nothing
  listens, sweeps, registers documents or opens a database. A host that seeds data at startup checks
  `TraxClientExport.Requested` first.
- **Started to export, never serves.** A host started with `--trax-export-client` refuses to start if it serves
  anyway, because it calls `app.Run()` rather than `RunTraxAsync`, whatever its data provider, including none: an
  exporting process skips its migration. The refusal names `RunTraxAsync`.
- **Only a host with a trax schema.** The manifest describes `/trax/graphql`. A host that serves only
  [contract schemas](/docs/sdk-reference/graphql-api/add-contract-schema) has none, and its export is refused with
  an `InvalidOperationException` that says so; a contract's clients are written from its schema file.
- **Only what a client sends.** The manifest lists the documents the host generates (each exposed machine's, and
  `runProgress`'s), never one under `operations`, and each exposed train's and query model's field and arguments.
  `Types` holds the SDL of the types those documents reach, and every type an exposed train's or query model's
  arguments and answer reach, its filter and sort inputs included, so a
  [client document](/docs/api/fetch-only-what-a-component-needs) may select any of it; nothing else. The root operation types
  and every type a namespace field reaches (`dispatch`, `discover`, `machines` and the namespaces under them) are
  left out, since each lists every sibling operation, so the rest of the schema stays on the server. A train's
  answer type is in its `Answer` instead.
- **The same bytes.** `Write` writes compact JSON and a final newline, the same bytes for the same content, so a
  committed manifest can be compared in CI.
- **Shared output schemas once.** When two or more outcomes, in any of the machines, carry the same output schema
  (invoking states whose trains answer with one type), `Write` puts it once under a top-level `$defs` and each
  outcome's `output` is `{"$ref": "#/$defs/<name>"}`. `Read` puts it back, so each machine's `Ir`, and the
  `IrHash` its documents carry, is the one the host exported. The generated twin likewise writes such a schema once,
  as a const each outcome names.
- **Format 3.** A train lists its `Arguments` where format 2 listed a generated document, since the host generates no
  document for a train any more. A format 2 file is exported again; a `trax client` of an earlier version refuses a
  format 3 file rather than generating functions with no document.
- **Format 4.** `Views` lists the documents of the views a host serves from features, which `trax client` writes a
  read function for in `views.g.ts`. A format 3 file is exported again.
- **Format 5.** `ViewPushes` lists each view's push, which `trax client` writes a watch function for beside the read
  function. A format 4 file is exported again.
- **One format.** `Read` refuses a file in any format other than `CurrentFormat`, naming both, and anything that is
  not a manifest. A newer file needs a newer tool; an older one is exported again.
- **Export the production configuration.** A machine's IR, and so every document id, can depend on configuration (a
  timer's duration, for one). Export with the configuration the host serves in production.

## Example

```csharp fragment
using Trax.Api.GraphQL.PersistedOperations.Extensions; // RunTraxAsync
using Trax.Effect.Configuration.ClientExport; // TraxClientExport

var app = builder.Build();

if (!TraxClientExport.Requested)
    await Seed(app.Services);

app.UseTraxGraphQL();
await app.RunTraxAsync(args);
```

```bash
ASPNETCORE_ENVIRONMENT=Production dotnet run --project Api -- --trax-export-client ../web/src/trax/manifest.json
```

## See also

- [The machines root](/docs/sdk-reference/graphql-api/machines#persisted-documents), the documents the manifest lists.
- [TypeScript package](/docs/sdk-reference/statemachine-api/typescript-package), what the generated client calls.
