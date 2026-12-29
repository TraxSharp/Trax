---
title: Trax CLI
description: "The trax CLI: generate scaffolds a hub from a schema, machine and lexicon work on machines, client writes a frontend client, deploy deploys the hosts."
type: reference
area: tooling
nav_order: 1
source:
  - Trax.Cli/src/Trax.Cli/Commands/GenerateCommand.cs
  - Trax.Cli/src/Trax.Cli/Generator
  - Trax.Cli/src/Trax.Cli/Schema
  - Trax.Cli/src/Trax.Cli/Commands/MachineCommand.cs
  - Trax.Cli/src/Trax.Cli/Commands/LexiconCommand.cs
  - Trax.Cli/src/Trax.Cli/Machines
  - Trax.Cli/src/Trax.Cli/Commands/MachineEvalCommand.cs
  - Trax.Cli/src/Trax.Cli/Commands/ClientCommand.cs
  - Trax.Cli/src/Trax.Cli/Clients
  - Trax.Cli/src/Trax.Cli/Commands/DeployCommand.cs
  - Trax.Cli/src/Trax.Cli/Commands/DeployAwsCommands.cs
  - Trax.Cli/src/Trax.Cli/Commands/DeployKubernetesCommands.cs
  - Trax.Cli/src/Trax.Cli/Deploy
  - Trax.Cli/src/Trax.Cli/Commands/TraxCommandLine.cs
---

# Trax CLI

`trax` is a .NET tool with five commands:

| Command | What it does |
|---|---|
| [`trax generate`](#usage) | Scaffolds a hub project (via `dotnet new trax-hub`: the GraphQL API, the scheduler and the console in one process) and a trains library from a GraphQL SDL file or an OpenAPI spec: one train per operation, with its junctions, input and output records, and wiring. |
| [`trax machine`](#state-machines-trax-machine) | Scaffolds a state machine, exports its IR, TypeScript twin and corpus, derives machines from features and their lexicon, and records and checks a decider's answers (`eval`). |
| [`trax client`](#frontend-clients-trax-client) | Generates a frontend's typed client from the client manifest a host exports, the operations console's client from the operations schema, or a .NET client for any schema the app calls. |
| [`trax lexicon`](#trax-lexicon-format) | Formats lexicon files. |
| [`trax deploy`](#deployments-trax-deploy) | Deploys the hosts named in `trax.deploy.json`: a compose stack, an AWS environment, or a Kubernetes namespace. |

## Prerequisites

- For `trax generate`, the `trax-hub` template. It ships in the `Trax.Samples.Templates` package
  (see [Project Templates](/docs/reference/templates)):

```bash
dotnet new install Trax.Samples.Templates
```

- `node` 22 or later on `PATH`, for `trax machine generate` and `trax client` (and `--check`), which generate twins
  with it. A CI image that runs them needs it too.
- The .NET SDK, for `trax generate`, which runs `dotnet new trax-hub`. It runs the `dotnet` named by
  `DOTNET_HOST_PATH` when that is an absolute path to a file (the .NET host sets it for a tool it runs), and
  otherwise the first `dotnet` in an absolute `PATH` entry. The current directory is never searched, as with
  `--node` below.

## Installation

Install as a global .NET tool:

```bash
dotnet tool install --global Trax.Cli
```

Or, so CI runs the version the repository pins, as a local tool. Create the manifest once at the repository root and
commit the `dotnet-tools.json` it writes (`.config/dotnet-tools.json` or `./dotnet-tools.json`, depending on the SDK):

```bash
dotnet new tool-manifest
dotnet tool install Trax.Cli
```

A fresh checkout, such as a CI container, restores it before running it:

```bash
dotnet tool restore
dotnet tool run trax client --manifest web/src/trax/manifest.json --out web/src/trax --check
```

## Usage

```bash
trax generate --schema <path> --output <dir> --name <project-name> [--type graphql|openapi] [--force]
trax generate --schema <file.graphql> --output <dir> --name <project-name> --contract [--path <path>] [--force]
trax generate --schema <file.graphql> --output <dir> --name <project-name> --check
```

### Options

| Option | Required | Description |
|--------|----------|-------------|
| `--schema` | Yes | Path to the schema file (`.graphql`, `.gql`, `.json`, `.yaml`, `.yml`) |
| `--output` | Yes | Output directory for the generated project |
| `--name` | Yes | Project name (used for namespace and `.csproj`) |
| `--type` | No | Force schema type: `graphql` or `openapi`. Auto-detected from file extension if omitted. |
| `--force` | No | Replace the output directory if it already exists, once generation has succeeded |
| `--contract` | No | Serve the GraphQL file as a contract schema, as written. The file's name is letters, digits, dashes, dots and underscores ending in `.graphql` or `.graphqls`. See [A contract schema](#a-contract-schema). |
| `--path` | No | With `--contract`: the path the hub serves the file at, such as `/ollo/graphql`. It starts with `/`. Default `/<file name without extension, in kebab case>/graphql` (`TrackerSchema.graphql` → `/tracker-schema/graphql`). Refused without `--contract`. |
| `--check` | No | Implies `--contract`. Write nothing: exit 1 when the file changed since the hub in `--output` was generated and a field has no train, or a mapping names a field the file no longer declares. |

`generate` builds the project in a hidden directory beside `--output` and moves it into place only
when every step has succeeded, so a failed run (most often a missing `trax-hub` template) leaves an
existing directory exactly as it was. `--force` is refused for the current directory, any of its
parents, and a directory with a git repository (`.git`) in it or anywhere below it, such as a
folder of side-by-side repositories; generate into a new directory instead.

### Supported schemas

GraphQL SDL, and OpenAPI 2.0 (Swagger) and 3.0 documents in JSON or YAML. OpenAPI 3.1 is not read: an
ASP.NET Core 10 API writes 3.1 by default, so export 3.0 for `trax generate` by setting
`options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0` in `AddOpenApi`. A file the CLI cannot read (3.1,
a YAML file that is not OpenAPI, a JSON, YAML or SDL syntax error, an unknown `--type` or extension) is
reported in one line naming the file, with the line and column for an SDL error, and the command exits 1.

### Examples

```bash
# Generate from a GraphQL schema
trax generate --schema ./schema.graphql --output ./MyProject --name MyProject

# Generate from an OpenAPI spec
trax generate --schema ./openapi.json --output ./MyProject --name MyProject

# Force schema type detection
trax generate --schema ./spec.yaml --output ./MyProject --name MyProject --type openapi

# Overwrite existing output
trax generate --schema ./schema.graphql --output ./MyProject --name MyProject --force
```

### Names and descriptions

Every name in the schema becomes C#: types, properties, enums and their values, operations,
the group each operation is filed under (its first OpenAPI tag, or the noun of a GraphQL field)
and the `--name` project name. Names become identifiers, namespaces and file paths, so after
the PascalCase conversion below each one must match `[A-Za-z_][A-Za-z0-9_]*`; `--name` may be
several of those joined by dots. A schema with any name that does not is refused before
anything is written (and before `--force` deletes anything), and the command exits 1 with every
offending name listed. Rename them in the schema and run it again.

The conversion already handles separators: `first-name`, `first_name` and `first.name` all
become `FirstName`. What it refuses is a name that is still not an identifier afterwards, such
as `2fa`, `application/json` as an enum value, a non-ASCII letter, or OData's `@odata.type`.
It also refuses two names in one type or one enum that the conversion turns into the same one,
such as `first-name` and `firstName` on one schema, or `in-progress` and `inProgress` in one
enum: the generated record would declare the member twice. Neither is renamed or dropped.
An OpenAPI operation's parameters and body properties share one input record, so the same rule
covers them: a path parameter `update_value` and a query parameter `updateValue` are refused. A
path parameter the body repeats under the same name (`id` in the path and in the body) is one
value and appears once.

The same goes for separate definitions that end up with one name. Two OpenAPI component schemas
whose last dotted segment is the same (`Billing.Dto` and `Shipping.Dto` both become `Dto`), a
type and an enum of one name, two operations (`user_count` and `userCount`), or two groups are
refused, and the message names each definition involved. Names that differ only in case
(`PlayerStats` and `Playerstats`) are refused too, because each becomes a file or folder and
those are the same path on macOS and Windows. Without the refusal one definition would silently
take the other's fields or overwrite its files.

Names the generator makes up itself are numbered instead of refused, since the schema never
chose them: an inline object or enum is named after its property, and a second `status` enum
with different values becomes `Status2` rather than reusing the first. An inline name never
takes the name of a component schema.

Descriptions and OpenAPI paths are copied as text, never refused. Each one is collapsed onto a
single line, with every control and format character (the bidirectional controls among them) made a
space, and escaped for where it lands: XML markup is escaped in `///` comments, and
backslashes and quotes are escaped in the `Description = "..."` string of the train attribute.

[`trax machine new`](#trax-machine-new-name) holds its arguments to the same rule: the machine name must make a
PascalCase identifier and `--namespace` must be a dotted one.

### A contract schema

A schema another party owns, written as SDL, is served exactly as written with `--contract`, rather than shaped
from the trains:

```bash
trax generate --schema tracker.graphql --output ./Tracker --name Acme.Tracker --contract
trax generate --schema tracker.graphql --output ./Tracker --name Acme.Tracker --check   # in CI
trax generate --schema ollo-context.graphql --output ./Ollo --name Acme.Ollo --contract --path /ollo/graphql
```

The trains library gets a train per field of `Query` and `Mutation`, and two per field of `Subscription`: a topic
train, which answers the name of the topic a subscriber hears (or throws to refuse them), and an answering train,
which answers the field's type each time that topic is published. Both take the same input. The hub gets the file
under `contracts/`, copied to its output, and `TrackerContract.cs`, named after the file, beside `Program.cs`:

```csharp fragment
public static TraxGraphQLBuilder AddTrackerContract(this TraxGraphQLBuilder graphql) =>
    graphql.AddContractSchema("tracker", contract =>
        Subscriptions(Mutations(Queries(contract.FromFile("contracts/tracker.graphql").At("/tracker/graphql")))));

private static ContractSchemaBuilder Queries(ContractSchemaBuilder contract) =>
    contract.Field("Query.item", f => f.Train<IItemTrain>());

private static ContractSchemaBuilder Mutations(ContractSchemaBuilder contract) =>
    contract.Field("Mutation.fileWork", f => f.Train<IFileWorkTrain>().Idempotent("input.idempotencyKey"));

private static ContractSchemaBuilder Subscriptions(ContractSchemaBuilder contract) =>
    contract.Field("Subscription.sessionChanged", f => f.Topic<ISessionChangedTopicTrain>().AnswerWith<ISessionChangedTrain>());
```

Each root type is mapped in methods of at most eight fields (`Queries`, `Queries2`, ...), so the file keeps to the
analyzer profile however many fields the schema has; a field with no arguments takes a record with no body.
`Program.cs` calls it first in `AddTraxGraphQL`. The schema's name is the file's name in kebab case, and so is its
path, `/<name>/graphql`, unless `--path` names the one the owner's clients call: Ollo's `ollo-context.graphql`, for
one, is served at `/ollo/graphql`, so it is generated with `--path /ollo/graphql`. `--check` reads only the hash and
the mappings, so it works the same either way. `trax` is the host's own schema and is refused. Each train is shaped
as `AddContractSchema` checks it at startup:

- **Input.** A field whose only argument is `input`, an input object, takes that input object's record. Any other
  field takes `<Field>Input`, a property per argument. Each property keeps its argument's name in camelCase,
  through `[JsonPropertyName]` where PascalCase would not give it back.
- **Output.** A record per object type and an enum per enum type, under `Models/`, with lists as `IReadOnlyList<T>`
  and `String` and `ID` as `string`, `Int` as `int`, `Float` as `double`, `Boolean` as `bool`. An enum's values must
  be UPPER_SNAKE, since the host writes each member that way. A root field the schema lets answer null gets a
  train whose output may be null (`Item?`), which the host serves as null.
- **Authorization.** Each train is `[TraxAuthorize]`, which admits any signed-in caller, with a comment asking you to
  narrow it with roles or a policy, or to make it `[TraxAllowAnonymous]`.
- **Idempotency.** A mutation with a non-null `ID` or `String` argument named `idempotencyKey`, at any depth of its
  input objects, is mapped with `.Idempotent("<path>")`: an argument of its own first, then the first one found
  through its input objects in order.

The host serves only object, input object and enum types, so a file with an interface, union, custom scalar,
`extend`, or a field of a non-root type that takes arguments is refused, naming each. So is a field or argument
whose type is a root type (`Query`, `Mutation`, `Subscription`, or the types `schema { ... }` names), an object type
read in (as an argument or an input field), or an input type answered (as a field of an object type), and a root
field whose train would take the name of a subscription's topic train (`sessionTopic` beside the subscription
`session`, both `SessionTopic`). A description in `"..."` that runs over several lines, which the GraphQL
specification does not allow, is read as the `"""..."""` block string it means, as the host reads it, and a parse
error after it still names its line and column in the file; any other file the specification does not accept is
refused.

`TrackerContract.SchemaSha256` records the file's SHA-256. `--check` compares the file with it: the same file
passes. A changed file fails when a field it declares has no `.Field(...)` mapping or a mapping names a field it no
longer declares, since the host would refuse to start, each named (`NO TRAIN Query.people`); otherwise it passes
with a note to set the new hash once you have checked that each train still fits, which the host checks at startup.
Generate the new file into another directory and copy its trains across.

## Schema-to-Train Mapping

### GraphQL

Each field on the `Query` type becomes a `[TraxQuery]` train. Each field on the `Mutation` type becomes a `[TraxMutation]` train. Subscription fields are served only from a [contract schema](#a-contract-schema); without `--contract` they are skipped, and named in a warning.

Fields added by `extend type Query`, `extend type Mutation`, or an `extend` of any other object, input or
enum type are merged into the type they extend, so a modular schema concatenated into one file generates
every operation it declares. An `extend` of a type the schema never defines is refused. Any other kind of
definition the generator does not read is named in a warning rather than skipped silently.

Field arguments become properties on the train's input record. A single argument that is one input object
(`createPlayer(input: PlayerInput!)`) contributes that input type's fields directly; a single argument that is
a list of them (`createPlayers(inputs: [PlayerInput!]!)`) stays one `List<PlayerInput>` property. The return
type maps to the output record or a shared model type.

The group a train is filed under is the field's noun: a leading verb (`get`, `add`, `set`, `list`, `update`
and so on) is removed only where it is its own word, so `addPlayer` goes under `Players` and `settings`
under `Settings`.

### OpenAPI / REST

Each endpoint becomes a train. `GET` endpoints become `[TraxQuery]` trains; `POST`, `PUT`, `DELETE`, and `PATCH` endpoints become `[TraxMutation]` trains.

Path parameters, query parameters, and request body fields are merged into a single input record. A body
with properties (inline, through a `$ref`, or across the members of an `allOf`) contributes each property. A
body without them (an array, a map, a primitive, a `oneOf`) becomes one property holding the whole body,
named by the operation's `x-codegen-request-body-name`, the Swagger 2.0 body parameter's name, or `Body`; an
object body that declares nothing adds nothing. The response schema becomes the output type.

## Generated Project Structure

The CLI produces two projects: a hub project (from the `trax-hub` template) and a shared trains library (generated from the schema). This follows the same pattern as the DistributedWorkers sample.

Given a schema with a `createPlayer` mutation and `getPlayer` query:

```
MyProject/
├── MyProject.Hub/                    # From dotnet new trax-hub
│   ├── MyProject.Hub.csproj          # + ProjectReference to trains library
│   ├── Directory.Packages.props      # The hub's package versions
│   ├── Program.cs                    # Patched: AddMediator scans trains assembly
│   ├── README.md
│   ├── appsettings.json
│   ├── Auth/, Data/                  # Template demo key and application DbContext
│   ├── Trains/                       # Template sample trains (HelloWorld, Lookup)
│   │   └── ...
│   └── tests/MyProject.Hub.Tests/    # Template test project
├── MyProject.Trains/                 # Generated from schema
│   ├── MyProject.Trains.csproj       # Class library, Trax versions pinned to the hub's
│   ├── ManifestNames.cs              # Centralized manifest external IDs
│   ├── GraphQLNamespaces.cs          # One constant per operation group
│   ├── Models/
│   │   └── Player.cs
│   └── Trains/
│       └── Players/
│           ├── CreatePlayer/
│           │   ├── ICreatePlayerTrain.cs
│           │   ├── CreatePlayerTrain.cs
│           │   ├── CreatePlayerInput.cs
│           │   └── Junctions/
│           │       └── CreatePlayerJunction.cs
│           └── GetPlayer/
│               ├── IGetPlayerTrain.cs
│               ├── GetPlayerTrain.cs
│               ├── GetPlayerInput.cs
│               └── Junctions/
│                   └── GetPlayerJunction.cs
```

### What gets generated

- **Hub project**: the `trax-hub` template (GraphQL API, scheduler and dashboard in one process), with its `Program.cs` patched to scan the trains library assembly and a `ProjectReference` to the trains library.
- **Trains library**: a class library containing all the domain code. Its csproj references each Trax
  package at the exact version the hub pins in its `Directory.Packages.props`, which does not reach the
  sibling folder, so the two projects always resolve the same Trax release. A hub that pins none (an
  outdated `trax-hub` template) is refused; reinstall `Trax.Samples.Templates`. So is a pin that is not a
  NuGet version or version range (`1.2.3`, `1.2.3-beta.1`, `1.*`, `[1.0,2.0)`), since it is written into the
  trains library's csproj, and a hub `Directory.Packages.props` or csproj that cannot be opened is reported as
  `Cannot read <path>: ...`.
  - **ManifestNames.cs**: centralized `const string` identifiers for each operation (kebab-case), matching the pattern used in the DistributedWorkers sample.
  - **Trains** are grouped into folders by noun (e.g., `createPlayer` and `getPlayer` both go under `Players/`).
  - **Each train** carries `[TraxAuthorize(Roles = "User")]`, as the hub's own trains do, so a caller needs a
    credential with the User role. In Development the hub registers a demo API key that holds it
    (`X-Api-Key: demo-key-do-not-use-in-production`), so `dotnet run` works as generated; outside Development
    every call is refused until you register real credentials. Change the roles, or set a `Policy`, per train;
    use `[TraxAllowAnonymous]` only for a train anyone may call.
  - **Shared types** referenced by multiple operations are placed in `Models/`.
  - **Enums** are also placed in `Models/`.
  - **Junctions** contain a `throw new NotImplementedException()` with a TODO comment. This is where you add your business logic.
  - For OpenAPI endpoints, the junction includes the original HTTP method and path as a comment.

### Why two projects?

This structure separates infrastructure from domain logic. The trains library can be referenced by multiple projects (an API, a scheduler, standalone workers) without duplicating train definitions. This is the same pattern demonstrated in the DistributedWorkers sample with `Trax.Samples.EnergyHub`.

## Type Mapping

### GraphQL to C#

| GraphQL | C# |
|---------|----|
| `String` | `string` |
| `ID` | `string` |
| `Int` | `int` |
| `Float` | `double` |
| `Boolean` | `bool` |
| `DateTime` | `DateTime` |
| `Date` | `DateOnly` |
| `Long`, `BigInt` | `long` |
| `Decimal` | `decimal` |
| `[T]` | `List<T>` |
| `T!` | `required T` |
| `T` (nullable) | `T?` |
| Custom scalars (`scalar UUID`) | `string`, with a TODO naming the scalar |
| Interfaces and unions | `object`, with a TODO naming the type |

A type with a field of its own name (`type Status { status: String! }`) is refused, because C# does not let
a member share its type's name.
A field named like a member every C# record has (`equals`, `toString`, `getHashCode`, `equalityContract`,
`printMembers`, `clone`, `deconstruct`, `getType`, `memberwiseClone`, `finalize`, `referenceEquals`) is refused too:
the generated record would declare it twice, or hide the one it inherits.

### OpenAPI to C#

| OpenAPI | C# |
|---------|----|
| `string` | `string` |
| `string` + `date-time` | `DateTime` |
| `string` + `date` | `DateOnly` |
| `string` + `uuid` | `Guid` |
| `string` + `uri` | `Uri` |
| `string` + `binary` | `byte[]` |
| `integer` | `int` |
| `integer` + `int64` | `long` |
| `number` | `double` |
| `number` + `float` | `float` |
| `boolean` | `bool` |
| `array` | `List<T>` |
| `object` + `additionalProperties` | `Dictionary<string, T>` |
| `$ref` | Named C# record |
| `enum` (string) | C# `enum` |
| `$ref` to a component that only names a primitive (`PlayerId: {type: string, format: uuid}`) | that primitive's type (`Guid`) |
| `$ref` to an object component with no properties | `object` (wherever it appears, maps and nested lists included) |

A `null` entry in a nullable string enum (`enum: [active, banned, null]`) is not a member; the property's
nullability carries it. Any other value in a string enum that is not a string is refused.

A schema with a property of its own name (`Notification` with a `notification` property) is refused, as it is
for GraphQL, naming both. The property is not renamed, because that would change the generated contract.

### Model names and framework types

A model may share its name with a .NET type: a schema with `Task`, `File` or `Exception` types
generates code that compiles. The trains, interfaces and junctions refer to framework types and
to the models by their fully qualified `global::` names, not through a `using` directive for the
models namespace, so neither can shadow the other.

Five names are the exception, because the mappings above write them for the framework type:
`Guid`, `DateTime`, `DateOnly`, `Uri`, and `Unit` (what an operation returning nothing produces).
A schema type or enum with one of those names is refused with the other names the generator cannot
emit; rename it in the schema.

## Output

On success `generate` prints the two project folders and these next steps, and exits 0:

1. `cd` into the hub project directory (`MyProject/MyProject.Hub`).
2. `dotnet restore`.
3. Fill in the junctions under `MyProject.Trains/`: each throws `NotImplementedException` beside a
   `TODO`.
4. `dotnet run`.

The hub keeps the template's in-memory data provider, so it runs with no database
([Switch a template to Postgres](/docs/reference/switch-a-template-to-postgres) moves it), and the
template's URLs: `http://localhost:5400/trax/graphql` for the GraphQL IDE and
`http://localhost:5400/trax/dashboard` for the operations console (Development only). Every GraphQL operation needs the
header `X-Api-Key: demo-key-do-not-use-in-production`.

## State machines (`trax machine`)

The `machine` command group scaffolds a [Tier-1 state machine](/docs/statemachine) and regenerates its
artifacts from the C# source: the [IR](/docs/sdk-reference/statemachine-api/ir-format), the TypeScript twin,
and the differential corpus. It replaces regenerating those by hand (or through a chain of update-flagged
tests), and it is the one command you run after every machine edit. See
[the codegen pipeline](/docs/statemachine/codegen-pipeline) for how the pieces fit together.

The IR is exported in-process from the compiled machine; the twin and corpus are produced by the engine's own
generators, which ship inside the `trax` tool with the engine compiled in. Twin and corpus generation needs
only `node` (>= 22) on `PATH`: no engine source and no npm install. The twin imports
[`@traxsharp/state-machine`](/docs/sdk-reference/statemachine-api/typescript-package), which the frontend
installs from npm. The installed package need not match the tool's version, only the IR format the twin records;
see [the codegen pipeline](/docs/statemachine/codegen-pipeline#generation-and-drift).

```bash
# Scaffold a new machine as one declarative C# file.
trax machine new checkout --output ./Machines --namespace MyApp.Machines --with-effect

# Export the IR, twin, and corpus (each to its own output root). --lang csharp writes a C# view instead.
trax machine generate --assembly ./bin/MyApp.dll \
  --ir-out ./machines/checkout --twin-out ./web/src/app/checkout --corpus-out ./machines/checkout

# A frontend with the host's client manifest and not its assembly: a C# view of one of its machines.
trax machine generate --manifest ./trax-client-manifest.json --machine checkout \
  --twin-out ./App/Machines --lang csharp --namespace MyApp.Machines

# Print its states and transitions (or --format mermaid|dot for a diagram source).
trax machine show --assembly ./bin/MyApp.dll

# Fail (exit 1) if any committed artifact is stale (the CI gate).
trax machine check --assembly ./bin/MyApp.dll \
  --ir-out ./machines/checkout --twin-out ./web/src/app/checkout --corpus-out ./machines/checkout
```

### `trax machine new <name>`

Scaffolds one declarative C# file, `<Name>Machine.cs`: the state and trigger enums, a context record, a
guarded transition, and the differential wiring, ready for `trax machine generate`. The machine derives from
`Machine<TState, TTrigger>` in `Trax.StateMachine.Persistence`, so the project holding the file needs
that package, at the version the CLI prints (the one it is built against). `generate` then reads the built
assembly, not the source.

| Option | Required | Description |
|--------|----------|-------------|
| `<name>` | Yes | Machine name as a kebab-case id (`checkout`, `ship-to-store`). The type prefix is the PascalCase form. |
| `--output` | No | Directory to write `<Name>Machine.cs` (default: current directory). |
| `--namespace` | No | Namespace for the generated file (default: `Machines`). |
| `--with-effect` | No | Include a run-once `ISnapshotEffect` stub and mark the terminal state committed. |
| `--force` | No | Overwrite the file if it already exists. |

### `trax machine generate`

Exports the IR from a compiled machine, or reads it from a host's client manifest, then generates the twin and/or
corpus. Each artifact has its own
output root, because a consumer typically splits them across trees (the IR and corpus in a shared machines
directory, the twin next to the frontend). Pass at least one `--*-out`. The run is atomic and idempotent: every
artifact is staged first, a node step that exits 0 without writing what it should is refused, and the staged
files are then swapped into place together, so a failure at any point, including an output root that cannot
be written, leaves every committed artifact as it was and removes any output directory the run created. If
putting a previous artifact back fails too, the error does not claim nothing changed: it names each artifact
and the `<file>.<token>.bak` path its previous content was left at, to move back by hand.

A frontend usually has the client manifest the host exported with `--trax-export-client`, not the server's
assembly: `--manifest` reads the machine's IR from it instead. The IR is refused unless it hashes to the manifest's
`irHash`, the version its persisted documents name, so a view generated from it and the documents it sends agree.
The generated view embeds that hash, and its `Create` refuses a manifest whose machine has another.

The assembly is searched for machines among the types that load. A type that cannot (a controller built on
ASP.NET Core, which the CLI does not carry, or a class deriving from a dependency missing from the build
output) is skipped, so a machine can live in a web project; when no machine is found the error lists why the
other types did not load.

The machine's id (what its `Id(...)` sets) names every artifact, so it must be kebab-case: lowercase
letters and digits in words joined by single hyphens, starting with a letter (`checkout`,
`ship-to-store`), the form `trax machine new` produces. `generate` and `check` refuse any other id
before writing anything.

| Option | Required | Description |
|--------|----------|-------------|
| `--assembly` | One of the two | Compiled assembly (`.dll`) containing the machine. |
| `--manifest` | One of the two | The client manifest the host exported with `--trax-export-client`, to read the IR from in place of `--assembly`. |
| `--machine` | No | Full type name of the machine, or its id with `--manifest` (`checkout`). Required only when there is more than one. |
| `--ir-out` | No | Directory to write `<id>.ir.json`. |
| `--twin-out` | No | Directory to write the typed view: `<id>.contexts.g.ts` and `<id>.machine.g.ts`, or with `--lang csharp` one `<Machine>.g.cs` (`Checkout.g.cs`). |
| `--lang` | No | The language of the typed view: `typescript` (the default) or `csharp`. Both are written from one model of the IR. The C# view declares the states and triggers as enums, a record per context and input, the IR with its hash (`<Machine>Machine`), and `<Machine>Client`, a typed client over [`Trax.StateMachine.Client`](/docs/sdk-reference/statemachine-api/dotnet-client) that predicts from that IR. It names every type it does not declare in full (`global::`) and imports no namespace, so it compiles with or without implicit usings, and a machine named after a runtime type (`ir` declares `IrMachine`) cannot hide it. A machine whose names would write two C# members or types of one name (states `foo` and `Foo`, triggers `go_on` and `goOn`), a field every record has (`toString`), a state or trigger C# cannot name (`$x`, `__arglist`, `value__`), or two fields of a record that differ only in case, is refused naming both, and so is a view whose file name another machine's view in the output folder holds ignoring case (`topic-map` and `topicmap`). `--import-style` and `--specifier` are refused with it. |
| `--namespace` | No | The C# view's namespace with `--lang csharp` (default `Trax.Machines`): dotted identifiers of ASCII letters, digits and `_`, none of them a C# keyword. Refused with any other language. |
| `--corpus-out` | No | Directory to write `differential.json`. |
| `--engine-src` | No | Generate the twin and corpus from this engine checkout's `src` directory, with the `tools/` beside it, instead of the engine bundled into the tool. For working on the engine itself; it needs `npm ci` in that checkout. |
| `--import-style` | No | Twin engine imports: `specifier` (one collapsed import from `--specifier`, for a frontend that installs `@traxsharp/state-machine` from npm; the default) or `relative` (paths into the engine's `src`, for a machine inside the engine checkout; the default with `--engine-src`, and refused without it, since those paths resolve only inside the checkout). |
| `--specifier` | No | Module specifier used with `--import-style specifier` (default `@traxsharp/state-machine`): an npm package name, optionally with a subpath (`@acme/engine/machines`). Anything else is refused, and so is `--specifier` with relative imports, where it would be ignored. |
| `--tools-dir` | No | The directory holding `generate-twin.mjs` and `generate-corpus.mjs` (default: the `tools/` beside `--engine-src`, else the ones bundled into the tool). It needs `--engine-src`, which those generators read the engine from. |
| `--node` | No | The `node` executable: an absolute path, or a name looked up on `PATH` (default: `node`). Only absolute `PATH` entries are searched, never the current directory, so a `node` file at the root of the checkout you run in is not run. A relative path such as `./node` is refused. On Windows only a real executable (`node.exe`) is run: a `node.cmd` or `node.bat` shim, which some version managers put on `PATH`, runs through `cmd.exe`, which parses its arguments a second time, so it is skipped in favour of a `node.exe` later on `PATH`, or refused by name when it is the only one, and a `--node` naming one is refused. |

#### Changes to `generate`'s defaults

Earlier versions of the tool required `--engine-src` to generate a twin and imported the engine by relative path,
and `--import-style specifier` defaulted to `state-machine` in the `@trax` scope, which Trax does not own on npm.
Now:

- without `--engine-src`, the twin imports the installed `@traxsharp/state-machine` (`--import-style specifier`);
  with it, the default is still `relative`;
- the default `--specifier` is `@traxsharp/state-machine`;
- a specifier twin's first lines name the import it was generated with and the options that change it, and its IR
  records the IR format the installed engine checks on load.

To generate as before, pass `--import-style relative --engine-src <engine/src>`, or `--specifier <module>` with the
name your frontend imports the engine by. See
[Regenerate twins after the trax machine generate defaults changed](/docs/migration-guides/trax-machine-generate-defaults).

### `trax machine check`

Takes the same options as `generate`. It regenerates to a temp location and diffs against what is committed,
printing `ok` / `DRIFT` / `MISSING` per artifact and exiting non-zero on any drift. Because it is the same code
path as `generate`, the two cannot disagree. Wire it into CI to fail a build whose artifacts are stale.

### `trax machine show`

Prints a compiled machine's states and transitions, so a machine can be read or reviewed without its C# or
its IR. It loads the machine exactly as `generate` does.

| Option | Required | Description |
|--------|----------|-------------|
| `--assembly` | Yes | Compiled assembly (`.dll`) containing the machine. |
| `--machine` | No | Full type name of the machine. Required only when the assembly has more than one. |
| `--format` | No | `text` (default), `mermaid` (a `stateDiagram-v2` source) or `dot` (Graphviz). |
| `--ascii` | No | Draw the text format with ASCII only, for a terminal without box or arrow glyphs. |

The text format is one block per state, in the IR's order, with each outgoing edge:

```
checkout  v1   initial: Cart   committed: Paid

Cart ◀ initial
  ── Next ─────▶ Review   guard: Add an item before reviewing.

Paid ■ committed
  ── Restart ──▶ Cart     reduce: reset

Review
  ── Back ─────▶ Cart
  ── Pay ──────▶ Paid     guard: A payable order needs items, a positive total, and a receipt.   reduce: set   ⚡ effect ICheckoutCharge (send only)
```

A guard shows its `Because(...)` text, or its rule when it has none; a reducer shows its kind; an edge that
runs a run-once effect shows the effect type and that it is send-only. A state that invokes a train lists
the train's outcome edges under their triggers (`Dealing.done`, `Dealing.failed`, `Dealing.cancelled`), in the
order they are tried, and they count toward reachability like any other edge. A state no edge from the initial
state reaches is marked `unreachable from the initial state`, and a state with no outgoing edge prints
`(no transitions)`. Colour is used only when output goes to a terminal and `NO_COLOR` is unset. A control
character in a name or guard message (an escape sequence, a carriage return) is printed as `?`, in every
format, so a machine cannot recolour, clear or retitle the terminal that shows it.

### `trax machine migrate`

Reserved for scaffolding a forward migration by diffing the context schema. Migrations are not yet carried in
the IR (a stored snapshot whose version does not match is rejected and the client starts fresh), so the command
prints that notice to stderr and exits 1, which fails a CI step that runs it rather than reporting a migration
that never happened.

### Machines from features

`trax machine from-gherkin`, `run`, `missing`, `usage`, `explain`, `eval` and `diagram` work on
[machines written as features](/docs/statemachine/write-machines-as-features), from a features directory and its
[lexicon](/docs/reference/lexicon), the one `*.lexicon` file in it. The six that read features (`from-gherkin`,
`run`, `missing`, `usage`, `explain` and `eval`) elaborate the lexicon to the glossary on every run, and refuse a directory
with no lexicon, two lexicons, or a lexicon beside a `glossary.json`. `--glossary <file>` reads a glossary's JSON
instead, for features not yet written with a lexicon; then `from-gherkin` writes no `glossary.json`, and removes one
already in `--out`. `--trains <dll>`, repeatable, gives the train assemblies the lexicon reads each train's input and
output records from, as the host does, so its `Takes:` and `Returns:` lines are optional and a `Returns:` that
disagrees with the record is a problem. Each command exits 1 with a message for a bad path, a bad lexicon (each problem at its line) or a bad glossary.

```bash
# Derive one IR per machine, host.json, access.txt and glossary.json into a directory the command owns.
trax machine from-gherkin --features ./features --out ./machines
# The same, reading Takes: and Returns: from the trains' records.
trax machine from-gherkin --features ./features --out ./machines --trains ./bin/MyApp.Trains.dll
# The CI gate: write nothing, fail when any committed file differs.
trax machine from-gherkin --features ./features --out ./machines --check
# Run the features in memory on the committed machines, as the host answers.
trax machine run --features ./features --machines ./machines --tags "@smoke and not @slow" --format junit --report results.xml
# What the lexicon names and no scenario shows, each with a scenario to paste.
trax machine missing --features ./features --out missing.feature
# Each lexicon phrase and the steps that say it.
trax machine usage --features ./features --unused
# What derivation read from each scenario: edges, guards, outcomes, timers, policies, starts, grants and views.
trax machine explain --features ./features --scenario "fires the oven"
# The event-storming board, with the scenarios behind each sticky.
trax machine diagram --machines ./machines --format html --out board.html
```

| Command | Options |
| --- | --- |
| `from-gherkin` | `--features` (required), `--glossary` (a glossary's JSON file, read in place of the lexicon), `--trains` (a train assembly, repeatable), `--out` (required: a directory holding only what the command writes, one `<machine>.ir.json` per machine, `host.json`, `access.txt` and `glossary.json`; a machine that no longer derives has its IR removed), `--check` (write nothing; exit 1 when any file in `--out`, `glossary.json` and `access.txt` included, differs, or when the features' `.answers` files are stale or a decision is under its `Eval: at least` floor). |
| `run` | `--features`, `--glossary`, `--trains`, `--machines` (required), locations as `file:line`, `--tags` (a tag expression), `--name` (a regular expression, repeatable), `--format` (`pretty`, `json` or `junit`), `--report` (a file), `--strict` (fail on steps about the UI too), `--dry-run`, `--fail-fast`. An undefined step always fails, and so does a selection that runs no scenario: one that matches none, or one whose every scenario is tagged `@host`, which only the host bindings run. A `@host` scenario selected beside others is skipped and does not fail the run. |
| `missing` | `--features`, `--glossary`, `--trains`, `--kind` (`machine`, `trigger`, `state`, `guard`, `refusal`, `outcome`, `view` or `grant`, repeatable), `--out` (the stubs, as one feature). It refuses features that do not derive. |
| `usage` | `--features`, `--glossary`, `--trains`, `--unused`. |
| `explain` | `--features`, `--glossary`, `--trains`, `--scenario` (a name to contain, any case, or a `file:line`). It derives in memory and writes nothing; features that do not derive are their problems and exit 1. |
| `diagram` | `--machines` (required), `--format` (`html`, `mermaid` or `json`), `--out`. |

### `trax machine eval`

The features check a decision's routing with no model: each When that names an outcome answers it. `eval` checks the
judgment instead. Every time a scenario reaches a decision and its When names a done or unsure outcome, that is a
labelled case: `eval` plays the scenarios in memory, asks a live decider each case with the judged field as the host
would, and reports per decision how many answers route where the features say, by the answer each case expects, each
miss with what it got, what each bar held back, and whether the decision's `Eval: at least` floor is met.

```bash
# Ask a decider on this machine and record its answers beside the features.
trax machine eval --features ./features --endpoint http://127.0.0.1:8080/v1/decide --model jev-1.13.0
# Ask a rule decider from an assembly you built instead, such as one standing in for a model.
trax machine eval --features ./features --decider ./bin/MyApp.dll --decider-type MyApp.KeywordTriage --model keywords-1
# The CI gate: ask nothing, fail when a recorded answer is stale or a decision is under its floor.
trax machine eval --features ./features --check --model jev-1.13.0
```

It writes `<name>.answers` beside each `<name>.feature` with a case, and removes any other `.answers` file under
`--features`. Each entry is keyed by the decision, the scenario's name as written, an outline row's values (hashed) and
which asking in the scenario it is, and holds the answer (option, confidence, probabilities, never words), the
decision's fingerprint, the decider key and model, and the SHA-256 of the judged text, never the text. `--check` fails
when the question or its options were reworded, the decider key, the model (when `--model` is given) or the text
changed, a scenario was added or is gone, or the recorded answers route under the floor. `from-gherkin --check` makes
the same check whenever an `.answers` file exists. Only the CLI reads the file; a host never replays it.

The decider is System One, and its endpoint comes from `--endpoint` only, never from the lexicon or `host.json`, so a
pull request cannot change where the features' text goes. An endpoint that is not loopback is refused without
`--allow-remote`. The API key is read from the environment variable `--api-key-env` names, `TRAX_DECIDER_API_KEY` by
default. Keep real customer messages out of the features: they are sent to the decider.

`--decider` asks a decider from an assembly instead of System One: a public class implementing `IDecider` with a public
parameterless constructor, such as a rule table a team uses before a model, or one standing in for a model in a sample.
It is loaded into the CLI's process and its code runs there, so name only an assembly you built. It is refused with
`--endpoint`. The model recorded is the one the decider names on its answer, else `--model`.

| Option | |
| --- | --- |
| `--features` | Required. The features directory and its lexicon. `--glossary` and `--trains` as for `from-gherkin`. |
| `--endpoint` | The System One decider's URL. |
| `--model` | The model to ask, pinned to a version. With `--check`, the model every recorded answer must come from. |
| `--api-key-env` | The environment variable holding the API key. |
| `--allow-remote` | Allow an endpoint that is not loopback. |
| `--decider` | An assembly holding the decider to ask in place of System One. |
| `--decider-type` | The decider's full type name, when the `--decider` assembly holds several. |
| `--check` | Ask nothing, write nothing; exit 1 when an answer is stale or a decision is under its floor. |

### `trax lexicon format`

Lays a lexicon out one way: two spaces of indent per block and its columns lined up. The reader ignores layout, so
what the lexicon elaborates to is unchanged.

```bash
# Format every *.lexicon under the current directory, or under the paths given.
trax lexicon format
trax lexicon format features/returns.lexicon
# The CI gate: write nothing, exit 1 when a lexicon is not in its layout.
trax lexicon format features --check
```

| Argument or option | What it does |
| --- | --- |
| `paths` | Lexicon files, or directories searched recursively for `*.lexicon`. Default: the current directory. |
| `--check` | Write nothing; exit 1 if a lexicon is not in its layout. |

A path that does not exist, no lexicon found, or a lexicon whose lines cannot be read (each problem at its line)
exits 1.

## Frontend clients (`trax client`)

`trax client` generates a frontend's typed client from the [client manifest](/docs/sdk-reference/statemachine-api/client-manifest)
a host exports, and reads nothing else: no running host, no database, no credential.

The host writes the manifest when it is started with `--trax-export-client <path>` and ends with
`await app.RunTraxAsync(args)` in place of `app.Run()`. `RunTraxAsync` is in the
`Trax.Api.GraphQL.PersistedOperations` package (`Trax.Api.GraphQL.PersistedOperations.Extensions`), which the
`trax-hub` template does not reference; [Serve features from the hub template](/docs/statemachine/serve-features-from-the-hub-template#6-export-the-client-manifest)
adds it.

```bash
dotnet run --project Api -- --trax-export-client web/src/trax/manifest.json   # on the host, production configuration
trax client --target react --manifest web/src/trax/manifest.json --out web/src/trax
dotnet tool restore && dotnet tool run trax client --target react --manifest web/src/trax/manifest.json --out web/src/trax --check   # in CI
```

| Option | What it does |
| --- | --- |
| `--target` | The framework. `react`, the default, or `dotnet`: with `--manifest`, a .NET client of the host (see [A .NET client of the host](#a-net-client-of-the-host)); with `--schema`, a client of a schema the app does not host. |
| `--manifest` | The manifest the host wrote with `--trax-export-client`. Required, unless `--operations` is given. |
| `--operations` | The operations schema, as SDL, in place of `--manifest`. Generates the client for documents that reach the operations surface, as the operations console's do. See [The operations console's client](#the-operations-consoles-client). |
| `--schema`, `--name` | A schema the app calls but does not host, as SDL, in place of `--manifest`, and the client's name (default: the file's name in PascalCase, `tracker.graphql` is `Tracker`). Writes a .NET client. Needs `--documents`. See [A schema the app does not host](#a-schema-the-app-does-not-host). |
| `--lang`, `--namespace` | With `--operations` only: the client's language, `typescript` (the default) or `csharp`, and the C# client's namespace (default `Trax.Operations`), held to the same rule as `trax machine generate`'s and never `Trax.Client` or a namespace inside it, which the client is written against. See [The operations console's client](#the-operations-consoles-client). With `--schema` or `--target dotnet --manifest`, `--namespace` is the client's namespace (default `<Name>.Client`), held to the same rule. |
| `--out` | The directory the client is written to, inside the frontend's source. Required. A file `trax client` wrote under it that the manifest (or with `--operations`, the documents) no longer generates is deleted, and a folder that leaves empty. Only files of the language being written are looked at: `*.g.ts`, or `*.g.cs` with `--lang csharp`, so the TypeScript and C# operations clients may share a folder or sit one inside the other. Two clients of the same kind may sit one inside the other as well: a folder below `--out` holding another one's root file (`index.g.ts`, or `Types.g.cs` for C#, with the same header) is not entered. A client whose files would land in another one's folder, or whose `--out` is inside a folder another one writes (`documents/`, `Documents/` in C#, a machine's folder), is refused before anything is written, since the two would take each other's files for stale ones. A client module is its own when its first line is its header. A twin is when it is `<machine>/<machine>.machine.g.ts` or `.contexts.g.ts` with the twin generator's header for that machine, and the previous run served the machine: the `manifest.json` it left in `--out` names it, or `<machine>/<machine>.client.g.ts` is still there. With neither, a twin is kept, so one `trax machine generate` wrote is never deleted. A run without `--documents` also deletes the `trax.documents.json`, `schema.graphql` and `graphql.config.yml` a run with them left at the root of `--out`: the editor's two files when they start with the header `trax client` writes, `trax.documents.json` when it is the object `trax client` writes (`format` 1 and its `documents`, nothing else). Any other file is left alone, a linked folder is not entered, and a file that is not a regular one (a FIFO, a device) is not read. A link at a path it writes, or at a folder on the way there, is refused, and nothing is written. |
| `--check` | Writes nothing; exits 1 when the client in `--out` is not what the manifest generates, naming each file. A checkout that writes CRLF is not a difference. |
| `--specifier` | The module the client imports the runtime from (default `@traxsharp/state-machine`). |
| `--tools-dir`, `--node` | As for `trax machine generate`: the twins are generated by the engine's own generator, under node 22 or later. `trax client` has no `--engine-src`: given an engine checkout's `tools/`, it generates from the `src/` beside it, so a trax built from source runs with `--tools-dir Trax.StateMachine/ts/tools` once `npm ci` has run in `Trax.StateMachine/ts`. |
| `--documents` | A glob of `.graphql` documents the frontend wrote (`src/**/*.graphql`), relative to the current directory unless it is absolute; repeatable. `*` matches within a folder, `**/` any folders, `?` one character. A glob that matches nothing is an error, and the `schema.graphql` it writes under `--out` is never read. See [Fetch only what a component needs](/docs/api/fetch-only-what-a-component-needs). |

It writes, under `--out`:

| File | What it holds |
| --- | --- |
| `format.g.ts` | The client format the code was generated for, checked against the installed runtime (`requireClientFormat`) before any other generated module runs. |
| `client.g.ts` | A few lines binding the package's runtime: `trax`, made by `createTraxClient(createClient)` from `@traxsharp/state-machine/client` over graphql-ws, and its functions. The transport is the package's, not generated, so a fix to it reaches an app with the package. It exports `configureTrax({ hub, token?, headers?, connectionParams?, user?, allowInsecureTransport?, maxResponseBytes?, requestTimeout? })`, which the app calls at startup and again when another user signs in. `hub` is the hub's address (`https://shop.example.com`), from which the endpoint `<hub>/trax/graphql` and its socket (`wss:`, or `ws:` for an `http:` hub) are derived; give `url` and `socketUrl` instead when the two are elsewhere, never both. `token` (a string, or a function read each time) is sent as `Authorization: Bearer <token>` on each request and as `authToken` in the socket's `connection_init`. `client.g.ts` also exports the shared socket and `TraxOperationError`. `user` is the signed-in user's id, which the remembered machines are kept under. When the id is known only after a signed-in call (an API key the host maps to a user), call `configureTrax` without `user`, make that call, then call it again with the same connection and `user`: that is the intended pattern, and the second call reconnects as any other does. Mount a `useRemembered<Machine>` only after it, since it throws while `user` is not given. Calling it again closes the socket, a machine server made before refuses to send (`CONNECTION_CHANGED`: its requests reject with it, and a controller over it stops with it rather than subscribing again), and every mounted machine hook renders again onto a server over the new connection and the new user, showing nothing of the instance before until the new one answers. Headers are read per request. A `socketUrl` given is an absolute `ws://` or `wss://` URL, never a path; a hub that is not an absolute `http:` or `https:` address with no query or fragment is refused. A credential such as an API key goes in both `headers`, for HTTP requests, and `connectionParams`, for the socket, since a browser's WebSocket carries no custom headers. Every train function and machine server refuses an absolute `http:` `url` whose host is not loopback (`localhost`, `127.0.0.0/8`, `::1`), since the headers would travel in cleartext; a relative `url` is the page's own origin and is accepted. The socket is held to the same rule: `wss://` is accepted, and `ws://` only to a loopback host or to the origin of a page served over `http:`; anything that is not an absolute `ws://` or `wss://` URL is refused. Both checks read the URL as text, so they work where `URL` cannot take an address apart (React Native), and a loopback host counts only as written plainly (`localhost`, `127.x.x.x`, `[::1]`, with no user before it). `allowInsecureTransport: true` lifts both refusals, and is only for a network you trust. `requireSecureSocket(socketUrl, allowInsecureTransport)` is exported for a page that opens its own graphql-ws client. A train function follows no redirect, refusing an answer a `fetch` followed one to anyway, and reads at most `maxResponseBytes` of an answer (16 MiB when not given), refusing a longer one, and gives up on a request with no whole answer within `requestTimeout` milliseconds (30 seconds when not given, `Infinity` to wait as long as the host takes) with a `TraxOperationError`; a machine server is given the same limits, and both read an answer the same way: a Node stream (a `fetch` such as node-fetch) by async iteration, and an answer with no body stream to read only when its `Content-Length` is within the limit. `configureTrax` refuses a `requestTimeout` that is not a positive number, and a `maxResponseBytes` that is not a positive whole number. An answer that is not 2xx and carries no GraphQL error is a `TraxOperationError` naming the status, never empty data, and so is a 2xx answer with no `data` object to read (`{}`, `null`, a number, `{ "data": null }`). Nothing about the host is generated into it. |
| `<machine>/<machine>.machine.g.ts`, `<machine>.contexts.g.ts` | The machine's twin. |
| `<machine>/<machine>.client.g.ts` | The machine's documents by id (`<machine>Documents`, the IR hash once and each document's operation and id), `<machine>Server()`, the client's `machineServer`, and the two hooks `createMachineHooks` binds: `use<Machine>(options)` over `useServerMachine`, which keeps a start in flight under `trax-start:<machine id>.<user>`, and `useRemembered<Machine>(options)` over `useRememberedMachine`, which keeps the instance of the `user` given to `configureTrax` across visits under `trax.<machine id>.<user>` (`rememberKey` replaces the `trax.<machine id>`). |
| `types.g.ts` | With `--documents`, or when a train can be followed: the enums and inputs the trains and query models take, as TypeScript, but the filter and sort inputs, which a document writes in its text. A type the manifest declares is written as itself wherever it is used, even when it shares a name with a scalar the generator knows (`enum Duration`), as the C# operations client reads it. An answer's object types are not declared here: each is typed where it is answered, so no type promises a field its document does not fetch. To name a part of an answer, index the result type (`PaymentsListChargesResult["charges"][number]`). |
| `progress.g.ts` | When a train carries [`[TraxRunProgress]`](/docs/sdk-reference/graphql-api/run-progress): the `RunProgress` and `RunProgressEvent` types its two documents answer and, bound from the package's `createRunProgress` and `createRunProgressHook`, `readRunProgress(runId)`, `followRunProgress(runId, onEvent, onEnd?)`, whose `onEnd` gets a `TraxOperationError` `CONNECTION_CHANGED` when `configureTrax` closes the socket before the run ends, and a `TraxOperationError` with no code, once, when the host sends a frame with neither data nor an error, which stops the stream, and `useRunProgress(runId)`, which reads your run once, follows it until it ends, reads it again after a lost event, and follows a failed run into the retry the scheduler queues (`runId` is the run shown, `earlier` the runs before it). A read that answers after a newer event arrived does not show its state over the event's, but the steps it holds that no event reported are shown. The run is read again once its stream opens and once more after it ends, so a hook mounted mid-run also shows a step the host sent before the stream opened and wrote after the first read. After `configureTrax` the run is read and followed again over the new connection, from an empty view: nothing the hook showed before (its state, steps, `ended` or `problem`) is shown on the new connection. When `configureTrax` names another `user`, the run id given before is the previous user's: the hook follows nothing and shows the empty view until a run id is given again. A token refresh for the same `user` follows the run again. |
| `views.g.ts` | When the host serves views from [features](/docs/statemachine/write-machines-as-features): for each, `read<View>View()`, which sends the view's persisted document by its id and answers `<View>ViewResult`, the fields it selects, and `<view>ViewDocumentId`. Where the host serves the view's push, also `watch<View>View(onView, onEnd?)`, which subscribes to it over the client's socket, hands `onView` the whole view at once and again whenever a write changes what it shows the caller, and returns the function that stops it, `<view>ViewPushDocumentId`, and `use<View>View()`, the hook over it: `{ view, error }`, `view` the latest push (null before the first) and `error` why the host ended the stream, watched again over the new connection after `configureTrax`. A caller who is not one of the view's readers is refused with `FORBIDDEN`. |
| `documents/<operation>.g.ts` | With `--documents`: `<operation>DocumentId`, the document's persisted id (`trax_client_<name>_<hash of its text>`), and a function named for the operation in camel case that sends it. Each required variable (non-null, with no default) is a parameter of its own, in the order the document declares them, and the rest go in a trailing `options` object: `mutation PlaceOrder($input: PlaceOrderInput!, $note: String)` gives `placeOrder(input: PlaceOrderInput, options: { note?: string \| null } = {}): Promise<PlaceOrderResult>`. It answers `<Operation>Result`, the fields it selects under the train's field, not the GraphQL `data` around them, typed from the manifest's types, a union or interface as one object per possible type told apart by `__typename`. A query model answers its connection (`nodes`, `pageInfo`, `totalCount` as selected) when it is cursor-paged, its collection segment (`items`, `pageInfo`, `totalCount`) when it is offset-paged, or its list. A query of several trains and query models answers each under its key, inside its namespace. Its doc comment names what each requires of a caller. This is the only function a train gets: the host generates no document for a train. A document that reads one page of a query model and selects its `nodes` also exports `<Operation>Node`, one node of that page, so a page never unwraps the connection itself (`catalogue` answers `CatalogueResult`, whose nodes are `CatalogueNode`). |
| `fragments.g.ts` | With `--documents`: each named fragment as a type of its name. Its fields are also written out where it is spread, so a component typed with the fragment takes any answer that has them. |
| `trax.documents.json` | With `--documents`: every operation as the host registers it, `{ "format": 1, "documents": [{ "name", "source", "text" }] }` in name order. `text` is the operation printed and every fragment it spreads, so reformatting a file or editing a comment keeps its id. The host names it in [`ClientDocuments(path)`](/docs/sdk-reference/persisted-operations/persisted-operations-builder). |
| `schema.graphql`, `graphql.config.yml` | With `--documents`: the manifest's types and the roots and namespaces that hold each train and query model, without directives, and a config naming them and the `--documents` globs, for the GraphQL editor extension. |
| `index.g.ts`, `manifest.json` | The re-exports, and the manifest the client was generated from. `index.g.ts` re-exports `configureTrax`, `requireSecureSocket`, `TraxOperationError` and `TraxConnection`; for each machine `<machine>`, `<machine>Server`, `use<Machine>` and `useRemembered<Machine>`; for each document its function and `<Operation>Result`; and every name `types.g.ts`, `fragments.g.ts`, `progress.g.ts` and `views.g.ts` export. A machine's `<machine>Documents` and a document's `<operation>DocumentId` are not re-exported: import them from their own module. |

A page served from another origin than the host (a Vite dev server on `localhost:5173` in front of a host on
`localhost:5280`) opens its socket only when the host allows the page's origin, through its CORS default policy's
`WithOrigins(...)` or `AllowSocketOrigins(...)`; otherwise the upgrade is answered `403` and no stream opens. See
[Allowed origins](/docs/sdk-reference/graphql-api/subscriptions#allowed-origins).

The generated client is committed, like a twin, so a frontend's build needs no .NET. CI exports the manifest from the
host and runs `--check`, which also catches a HotChocolate change that moved a document's id. Every name from the
manifest is checked before it is written: a machine id or an operation name that is a word TypeScript reserves, a
GraphQL type or fragment named for a type operator (`keyof`, `readonly`, `unique`, `infer`), which no annotation can name, two
that generate one name (`map-2d` and `map2d`), two documents whose files differ only in case, a train field that is not
a GraphQL name, an enum with no values (in the operations schema too, for either language), and a name the client's runtime exports (`configureTrax`), a machine's client module declares
(`server`, `socket`) or a document's module imports or declares (`sendDocument`, `<operation>DocumentId`) are refused, and so
is a field of an input type or a document's variable named `constructor`: every JavaScript object has one, so
TypeScript would accept no object for a type that declares it. Rename it on the host or in the document. A string is
written as a literal and a description cannot close its comment. Each machine's IR must name the machine, its states,
triggers and outcomes must be identifiers and no state or trigger may be named after an `Object.prototype` member
(`__proto__`, `constructor`), its `context`, `invariants` and `inputs` must be keyed by its own states and triggers,
no object in it may hold a `__proto__` key, and it must hash to the `irHash` its documents carry, or nothing is generated.
With `--documents`, each document is checked as the host checks it at startup: one named query or mutation per file
(a file may hold only fragments), its root `discover` or `dispatch`, under it only the manifest's trains and their
namespaces, a mutation exactly one train, no directive; every field, argument, variable and fragment as the
manifest's types allow, no variable unused, no fragment unused or spreading itself, and no key naming two different
selections. A nullable variable may be passed to a non-null argument or input field that has a default, as GraphQL
allows. Every refusal is reported at once, each with its file, line and column. An operation or fragment name
that another part of the client already uses is refused like any other name. A malformed manifest is refused with a sentence
saying where. The app installs `graphql-ws` beside `@traxsharp/state-machine` (`npm install @traxsharp/state-machine
graphql-ws`), and the generated code typechecks under the `tsconfig` a Vite React template writes
(`erasableSyntaxOnly`, `verbatimModuleSyntax`, `noUnusedLocals`).

### A .NET client of the host

A .NET caller of the host (a test, an agent, a terminal tool) gets a typed client of everything the manifest lists,
over [Trax.Client](/docs/sdk-reference/client-api/dotnet-client), from the same manifest and the same documents a
React page is generated from:

```bash
trax client --target dotnet --manifest web/src/trax/manifest.json --documents 'web/src/graphql/*.graphql' --name Shop --out tests/Shop.Tests/Client
trax client --target dotnet --manifest web/src/trax/manifest.json --documents 'web/src/graphql/*.graphql' --name Shop --out tests/Shop.Tests/Client --check   # in CI
```

`--name` is required: `Shop` writes `ShopClient` and `ShopDocuments`, in the namespace `--namespace` names (default
`Shop.Client`). `--documents` is optional; give it the files the page is generated from, so each document's id is the
one the page's `trax.documents.json` registers (the id is computed from the document's text; run from the same
directory and the two files are byte for byte the same). `--lang`, `--specifier`, `--tools-dir`, `--node` and `--operations` are refused beside it.
It writes, under `--out`:

| File | What it holds |
| --- | --- |
| `Types.g.cs` | The manifest's enums and inputs, as for the operations console's C# client: a machine's state enum (`CheckoutMachineState`), `RefusalCode`, each event's input. |
| `Machines/<Machine>.g.cs` | `<Machine>Snapshot`, the instance as the host answers it (`Id`, `Revision`, `State`, `Context`, `DueAt`, `AvailableEvents`, `Problem` with its `Code` and `Message`, `InvokedRun`), with a record per object it selects (`<Machine>SnapshotContext`); `<Machine>Change`, one event of its push; `<Machine>Discarded`; and `<Machine>Machine`, a method per operation: `StartAsync(requestId?)`, one per event named after it (`SetLinesAsync(id, input, requestId?, clientResult?)`), `GetAsync(id)`, `DiscardAsync(id, requestId?)` and `ChangedAsync(id)`, the push as `IAsyncEnumerable<TraxStreamEvent<<Machine>Change>>`. Each answers `TraxAnswer<<Machine>Snapshot>`, a refusal in `Problem` or in the answer's errors. A `requestId` left out is a new one, so a call sent twice on purpose passes the same one. |
| `Documents/<Operation>.g.cs` | With `--documents`: `<Operation>Variables`, and `<Operation>Result`, what the document selects under the one train or query model it reads (the whole answer when it reads several). |
| `Views.g.cs` | When the host serves views: `<View>ViewResult`, the view as its document selects it, which its push answers too. |
| `<Name>Client.g.cs` | `<Name>Client`, built over an `ITraxTransport` or a `TraxClient`: a property per machine (`Checkout`), a method per document (`PlaceOrderAsync(input)`), `<View>ViewAsync()` and, where the host pushes the view, `<View>ViewChangedAsync()`. A variable that must be given is a parameter; any other may be left out, and is then not sent. |
| `trax.documents.json` | With `--documents`: the same file the React client writes, so a host with no page can register them from it. |

```csharp fragment
var checkout = new ShopClient(transport).Checkout;
var started = await checkout.StartAsync();
var id = started.Data?.Id ?? throw new InvalidOperationException(started.Message);
var answer = await checkout.SetLinesAsync(id, new() { Lines = [new() { Sku = "MUG", Quantity = 2 }] });
if (answer.Data?.Problem is { Code: RefusalCode.GuardFailed } problem)
    Console.WriteLine(problem.Message);
```

Every document goes by the id the host registered: a machine's and a view's as the manifest lists them, the app's as
`trax.documents.json` does. Each method is named after the operation it sends, so an event renamed on the host is a
compile error in the code that sends it once the client is generated again. Start, `get` and every event must select
what `get` selects, which a host's own documents do, or the manifest is refused. A machine id that makes no C# type
name, and a name that two parts of the client would both take (a GraphQL input named `CheckoutSnapshot`, a document
named like a machine's operation), are refused, naming both. Every type is `internal`. Its files carry their own
header, so it may share `--out` with the other clients; a file it wrote that the manifest no longer generates (a
machine the host stopped serving) is deleted, and so is its `trax.documents.json` when a run has no `--documents`.

### The operations console's client

The operations console (`Trax.Api.Dashboard`) sends only the documents in its `src/graphql/`, through a client
`trax client --operations` generates from them and from the operations schema. A host's client manifest never lists
the operations surface, so this mode reads no manifest:

```bash
trax client --operations operations.graphql --documents 'src/graphql/*.graphql' --out src/trax
trax client --operations operations.graphql --documents 'src/graphql/*.graphql' --out src/trax --check   # in CI
```

Each document is checked as a host checks a console document before it registers it: one named operation per file,
no alias at the root and no directive; a query or mutation selects only `operations`, or only `persistedOperations`;
a subscription selects one of the operator's streams (`onTrainStateChanged`, `onDataChanged`, `onJunctionEvent`,
`onMachineInstanceChanged`). Every field, argument and variable is checked against the schema as above. It writes,
under `--out`:

| File | What it holds |
| --- | --- |
| `client.g.ts` | The runtime, which imports only `graphql-ws`. `configureTraxOperations(transport)`, `execute`, `send` and `subscribe`, which go through the transport the app gives it, and `httpTransport({ url, socketUrl, headers?, connectionParams?, byId?, socket?, fetch?, allowInsecureTransport?, maxResponseBytes?, requestTimeout? })`: every request as POST, one socket for the streams. It refuses, when it is made, an absolute `http:` `url` and a `ws:` `socketUrl` whose host is not loopback (a `ws:` socket to the origin of a page served over `http:` is accepted, as a relative `url` is), and a `url` that starts with two slashes either way round (`//host/...`, `\\host\...`), which names a host but no scheme, unless `allowInsecureTransport: true` says the network is trusted. Both are read as text, as the machine client's are, so a loopback host counts only as written plainly; `requireSecureEndpoint` and `requireSecureSocket` are exported for a page that builds its own client. A request follows no redirect, and an answer a `fetch` followed one to anyway, an answer that is not 2xx and carries no GraphQL error, an answer longer than `maxResponseBytes` (16 MiB when not given), a request with no answer within `requestTimeout` milliseconds (30 seconds when not given, `Infinity` to wait as long as the host takes; any other value that is not a positive number is refused with a `RangeError` when the transport is made, as is a `maxResponseBytes` that is not a positive whole number), and a 2xx answer with neither data nor an error (`{ "data": null }`, `{ "errors": [] }`) are each a `TraxTransportError`. An answer is read as a machine server reads one: a Node stream (a `fetch` such as node-fetch) by async iteration, and an answer with no body stream to read only when its `Content-Length` is within the limit, a `TraxTransportError` otherwise. `send` holds a transport the app gives to the same rule, and a stream frame with neither ends the stream through `sink.error` with one. A socket the host closes with 4401 or 4403 is not opened again: each stream over it ends through `sink.error` with the close event. An `error` message on a stream ends it with a `TraxOperationError`, as a frame with errors does. A document goes by its id when `byId` says so (by default, when it has one), with no text; otherwise as text. `TraxOperationError` holds the errors of an answer, `TraxTransportError` a request that got none. |
| `types.g.ts` | The enums and inputs the schema declares. |
| `documents/<operation>.g.ts` | `<operation>Document`, the operation's name, kind, id (`trax_console_<name>_<hash of its text>`, or `null` for persisted-operation management, which a host runs as text) and text; `<Operation>Variables` and `<Operation>Result`, typed from the schema; and `<operation>(variables)`, or for a subscription `<operation>(variables, sink)`, which returns the function that stops it. |
| `console-documents.json` | Every document with an id, `{ "format": 1, "documents": [{ "name", "text" }] }` in name order: the file `Trax.Api.Dashboard` embeds and a host registers. |
| `index.g.ts` | Everything above re-exported. |

A .NET operator frontend, such as `trax-console`, gets the same client in C# from the same documents and the same
checks, over [Trax.Client](/docs/sdk-reference/client-api/dotnet-client):

```bash
trax client --operations operations.graphql --documents 'src/graphql/*.graphql' --lang csharp --namespace My.Console.Operations --out Operations
```

| File | What it holds |
| --- | --- |
| `Types.g.cs` | The enums and inputs the schema declares. An enum value is named in PascalCase and sent as written (`LAST24_HOURS` is `Last24Hours`). A value a newer host sends that the enum lacks is read rather than failing the answer, written back as the host sent it, and told apart with `TraxEnum.IsUnknown`. |
| `Documents/<Operation>.g.cs` | `<Operation>Variables`, a record whose required variables are `required` properties and whose others are `Optional<T>`, left out of the request unless set (set to `null`, they send null); `<Operation>Result` and a record per object it selects, named by the path to it (`ExecutionsResultOperationsExecutionsItems`); `TraxOperations.<Operation>`, the document with its name, kind, id and the text the id is computed from, byte for byte; and `client.<Operation>Async(variables)` on `TraxClient`, or for a subscription `client.<Operation>(variables, onEvent)`, which returns the handle that stops it. A document with no variables takes none, and a query or mutation whose variables may all be left out can be sent without them (`client.RunsAsync()`). |

Every type is `internal`: the client belongs to the app it is written into. What it takes from Trax.Client and the BCL
is written from `global::`, so a schema type named `Optional` or `TraxClient` gets its own record and changes nothing
else. A property that would take its record's name, or a member every record has (`Equals`, `ToString`,
`EqualityContract`, `GetType` and the like), gets `Value` after it (`ToStringValue`). Two names that would still
collide are refused, naming both: a document named `TraxOperations`, a subscription named `TraxOperationsClient`, a
schema type named like a document's `<Operation>Variables` or `<Operation>Result`, and an input named like a member every
record has (`Equals`, `ToString`), which its record would declare beside its own name. It writes no `console-documents.json`;
the host registers the documents from the TypeScript client's. A union or interface selection is refused, since the
C# client does not type one yet; the console selects none.
### A schema the app does not host

An app that calls a GraphQL schema someone else owns, served by a Trax host as a
[contract schema](#a-contract-schema) or by anything else, gets a .NET client for the documents
it wrote against it, over [Trax.Client](/docs/sdk-reference/client-api/dotnet-client):

```bash
trax client --schema tracker.graphql --documents 'ops/*.graphql' --target dotnet --out Tracker
trax client --schema tracker.graphql --documents 'ops/*.graphql' --target dotnet --out Tracker --check   # in CI
```

`--target dotnet` may be left out, since `--schema` writes only that client; `--manifest`, `--operations`, `--lang`,
`--specifier` and `--tools-dir` are refused beside it. Each document is checked against the schema: one named
operation per file and no directive, since the typed result reads every field it selects; a query or mutation selects
any fields of its root type, a subscription exactly one. Every field, argument, variable and fragment is checked as
above, and every refusal is reported at once. It writes, under `--out`, with `Tracker` for the name:

| File | What it holds |
| --- | --- |
| `Types.g.cs` | The enums and inputs the schema declares, as for the operations console's C# client. |
| `Documents/<Operation>.g.cs` | `<Operation>Variables`, `<Operation>Result` and a record per object it selects, as above, and `TrackerDocuments.<Operation>`, the `TraxDocument<TVariables, TResult>` with its name, kind and text. It has no id: a host that does not know the app registers none of its documents, so each is sent as text. |
| `TrackerClient.g.cs` | `ITrackerClient`, a method per document, and `TrackerClient`, which implements it over a `TraxClient`. A query or mutation is `Task<TraxAnswer<<Operation>Result>> <Operation>Async(variables, cancellationToken)`, its refusal or transport failure inside the answer. A subscription is `IAsyncEnumerable<TraxStreamEvent<<Operation>Result>> <Operation>Async(variables, cancellationToken)`, read with `await foreach` through `TraxClient.SubscribeAsync`: each `Next`, `Interrupted` and `Resumed` in order, and last the `Ended` whose `Reason` says why, `Refused` and `Lost` being the two after which the app reads again. A document with no variables takes none, and one whose variables may all be left out may be sent without them. |

```csharp fragment
ITrackerClient tracker = new TrackerClient(new TraxClient(transport));
await foreach (var change in tracker.SessionChangedAsync(new() { Id = id, Participant = me }, stopping))
{
    if (change is TraxStreamEvent<SessionChangedResult>.Ended { Reason: TraxStreamEndReason.Refused or TraxStreamEndReason.Lost })
        await ReadSessionAgainAsync();
}
```

The stream is returned rather than its frames alone so the app sees why it ended. Every type is `internal`, and the
names are held to the same rules as the operations console's C# client; `TrackerDocuments`, `ITrackerClient` and
`TrackerClient` are taken too, and a schema type of one of those names is refused. Its files carry their own header,
so this client and the operations console's may share `--out` without either deleting the other's files.

## Deployments (`trax deploy`)

`trax deploy` turns the projects named in `trax.deploy.json` into a deployment. What each host needs (its
database, its roles, its endpoints) is not written in the file: trax runs each project once with
`--trax-export-deploy`, in Production, and reads what the host reports
([DeployManifest](/docs/sdk-reference/configuration/deploy-manifest)). A host that would refuse to start in
Production refuses the deploy the same way, before anything is written. The export runs with a stand-in for each
connection string, setting and secret, none of which reaches anything: Postgres and RabbitMQ on `.invalid` hosts,
RabbitMQ's over `amqps://`, each setting an `https://` URL and each secret the base64 of 37 bytes, so a host that
checks their shape when it starts gets past the check. A run still going after ten minutes, its
build included, is stopped and the deploy fails with what it printed: a host that calls `app.Run()` serves instead
of reporting.

```bash
# Write a first trax.deploy.json from the Trax host projects under this directory.
trax deploy init --app orders

# Write compose.yaml and .env.example beside it, and build each service's image.
trax deploy --target compose --build

# Deploy one environment, to the target it names.
trax deploy --env staging
```

| Command | Options |
|---|---|
| `trax deploy` | `--env <name>`: the environment to deploy. `--target compose\|aws\|kubernetes`: without `--env`, `compose` (the default); with it, must match the environment's target. `--out <dir>`: where compose writes `compose.yaml` and `.env.example` (default: beside the file). `--build`: also build each service's image, tagged `latest`. `--force`: replace the hosts even when work is still busy at the end of the drain (see [Drain before a rollout](#drain-before-a-rollout)). |
| `trax deploy init` | `--app <name>` (default: this directory's name, lower-cased), `--target compose\|aws\|kubernetes` (the environment it adds, below), `--region` and `--domain` (the `production` environment's, with `--target aws`), `--force` to replace an existing file. It writes `trax.deploy.json` in the current directory. |
| `trax deploy plan` | `--env <name>`. Writes what a deploy would apply under `.trax/deploy/` and changes nothing. `--json`: [below](#machine-readable-output). |
| `trax deploy status` | `--env <name>`. `--json`: [below](#machine-readable-output). |
| `trax deploy logs <service>` | `--env <name>`, `--follow` to keep printing new lines, `--since <minutes>`: how far back to start, 60 when left out. |
| `trax deploy destroy` | `--env <name>`, `--delete-data` (below, per target), `--yes` to skip typing the stack's or namespace's name back. |
| `trax deploy secret set <name>`, `trax deploy secret list` | `--env <name>`. The aws target, and the kubernetes target on EKS. |

Every command but `init` takes `--file <path>`, the `trax.deploy.json` to read (default: the one in the current
directory); paths in it, and the `.env` and `.trax/deploy/` it uses, are relative to that file. `--out` and `--build`
apply only to compose: a deploy whose environment targets aws or kubernetes ignores both, since those targets build
and push their images themselves and write nothing for you to run.

### Machine-readable output

With `--json`, `plan` and `status` print one JSON object on stdout and everything else (the hosts' exports, what
was written) on stderr. Every key is always present, `null` where the target has no such value. The exit code is 0
when the command ran, whatever state it found, and 1 when it was refused or failed; then stdout is empty and stderr
says why.

`plan --json`:

```json
{
  "environment": "staging",
  "target": "kubernetes",
  "files": ["/src/orders/.trax/deploy/kubernetes/orders-staging/08-deployment-hub.yaml"],
  "objects": [{ "kind": "Deployment", "name": "hub" }]
}
```

`target` is `aws`, `kubernetes` or `podman`. `files` is every file the plan wrote. `objects` is what they create: a
Kubernetes object by kind and name, or a CloudFormation stack as `{ "kind": "Stack", "name": "orders-production" }`.
Under podman it is empty.

`status --json`:

```json
{
  "environment": "production",
  "target": "aws",
  "deployed": true,
  "url": "https://orders.example.com",
  "namespace": null,
  "context": null,
  "stacks": [{ "name": "orders-production-base", "status": "UPDATE_COMPLETE" }],
  "services": [
    {
      "name": "orders-hub",
      "desired": 1,
      "ready": 1,
      "pending": 0,
      "rollout": "COMPLETED",
      "taskDefinition": "arn:aws:ecs:...:task-definition/orders-production-hub:4",
      "kind": null,
      "image": null
    }
  ]
}
```

`deployed` is false when the runtime stack (aws) or the namespace (kubernetes) does not exist. On aws, `stacks` lists
the foundation and the runtime that exist, and each service has `pending`, `rollout` (the ECS deployment's rollout
state) and `taskDefinition`. On kubernetes, `namespace` and `context` are set, `url` is null and `stacks` empty, and each
Deployment or StatefulSet has `kind` and `image`.

The AWS permissions and Kubernetes RBAC a deploy needs are in [Deploy permissions](/docs/reference/deploy-permissions).

Each environment under `environments` names its target: `compose`, `aws` or `kubernetes`, so one file can hold
a compose stack for one machine, staging on a Kubernetes cluster and production on AWS. With `--env`, the
environment's target decides, and a `--target` given beside it must match it or the deploy is refused naming both.
Without `--env`, `--target compose` (the default) writes the podman stack below; `--target aws` and
`--target kubernetes` need an environment.

Every image is built from its project's committed lockfiles: trax runs `dotnet restore --locked-mode` on the
project, then `dotnet publish --no-restore`, so a deploy never rewrites a `packages.lock.json` and stops on one that
has drifted. The app is published for no particular runtime, and the aws and kubernetes targets make its image for
linux-x64 (`-p:ContainerRuntimeIdentifier=linux-x64`), which runs it as `dotnet <app>.dll`. A project needs no
`RuntimeIdentifiers` for this, and should not list them: with them, restore downloads runtime packs that no
lockfile pins.

### `trax.deploy.json`

```json
{
  "version": 2,
  "app": "orders",
  "services": {
    "hub": { "project": "Orders/Orders.csproj" },
    "worker": { "project": "Orders.Worker/Orders.Worker.csproj", "count": 2 }
  },
  "connectionStrings": { "trax": "Trax", "rabbitMq": "RabbitMq" },
  "settings": ["Auth__Authority", "Auth__Audience"],
  "secrets": ["Stripe__ApiKey"],
  "environments": {
    "local": { "target": "compose", "engine": "docker" },
    "staging": {
      "target": "kubernetes",
      "profile": "try",
      "database": { "inCluster": true },
      "settings": {
        "Auth__Authority": "https://issuer.example.com",
        "Auth__Audience": "orders"
      }
    }
  }
}
```

| Key | Meaning |
|---|---|
| `app` | Lower case, a letter first, then letters, digits or dashes. Names the database, its user and the images. |
| `services` | Each deployed project, relative to the file, under its service name. `port` is the loopback port compose publishes a hub's HTTP on. `count` is how many copies run; a service whose host runs the `api` or `scheduler` role runs one. `memory` is the memory each copy may use, in MiB, at least 128; with none a copy has no memory limit (on aws a Fargate task needs one, so it gets 1024). `cpus` is the CPU each copy may use (`1.5`), from 0.1 to 16; with none, no limit (on aws, half a vCPU). `pids` is how many processes and threads a copy may run, at least 64; 512 when left out. Only compose applies it: Kubernetes and Fargate have no per-container process limit, so an aws or kubernetes environment refuses a file whose services name `pids`. Set `memory` in production: a copy with no limit that leaks can take the memory Postgres and its neighbours need, and on Kubernetes a pod with no request or limit is the first evicted when its node runs short. `init` names a lone project `hub` and several by the last part of their names. |
| `connectionStrings` | The name under `ConnectionStrings:` the hosts read Postgres from, and the name they read RabbitMQ's settings under. Default `Trax` and `RabbitMq`. |
| `settings`, `secrets` | Configuration the deployment must supply, as environment names (`__` for `:`). Every one is required. |
| `services.<name>.secrets` | The secrets, of those listed under `secrets`, this service reads. Without it the service is given every one, as before; with it only those (`[]` for none). On aws each such service, and the migrate task when the migrator names them, gets an ECS execution role of its own allowed only its secrets; on EKS a pod role of its own; on any cluster and under the podman runtime its containers reference only those keys of the Secret. Compose gives every service the whole `.env`. A name not listed under `secrets` is refused. Under the `production` profile, on every target, a service without it is refused when the file lists any secrets, so a compromised worker cannot read the API's keys; `init` writes `[]` for each service. |
| `environments` | Each environment by name (lower-case letters and digits), with its `target` and that target's keys below. |
| `egressImage` | The egress image to run beside a service that names `egress`, by digest (`ghcr.io/traxsharp/trax-egress@sha256:...`). Without it, the one this trax was released with. A development build of trax has none, and refuses `egress` until the file names one. |

A version 1 file, from before environments named their target, still reads: each of its environments is `aws`. trax
writes version 2.

### Egress

A service's `egress` lists the domains it may reach. A service that names it reaches those, the deployment's own
database and broker, and nothing else:

```json
"services": {
  "hub": { "project": "Orders/Orders.csproj", "egress": ["api.anthropic.com", "registry.example.com:8443"] }
}
```

Each entry is a domain, reached over TLS on 443, or on the port after it. Lower case, at least two labels, no
wildcard, scheme, path or address, at most 64 entries, each named once; anything else is refused when the file is
read. An empty list allows only the deployment's own services. A service without `egress` is left open under the
`try` profile, and under `production` it is refused, naming the service: give it `[]` or the domains it reaches.
`init` writes `[]` for each service (but on aws, below). Without `--env`, compose has no profile and leaves it open.

It is held by [the egress image](/docs/reference/egress-image), run beside the service:

| The service tries | What happens |
|---|---|
| A listed domain on its port | Connected, to an address that domain resolves to. The name it asks for over TLS is checked, so an address it dialled itself is not what is reached. |
| An unlisted domain | It does not resolve, and a TLS connection asking for it is reset. |
| DNS to any resolver, its own included | Answered by the egress resolver, which knows only the listed names. A name made of data never leaves the pod. |
| Instance metadata, the LAN, the tailnet, a public address with no listed name | Reset. |
| The deployment's Postgres and RabbitMQ | Connected, by the name the deployment gives them, at what that name resolves to now. |
| UDP other than DNS, IPv6 | Refused. |
| Changing the rules | Refused: the service keeps every capability dropped. |

Every target says what it does with it:

| Target | Egress |
|---|---|
| compose | A sidecar, `<service>-egress`, applies the rules, gives up root and every capability, and serves; the service joins its network and PID namespaces (`network_mode: "service:<service>-egress"`, `pid: "container:<app>-<service>-egress"`) and starts once it is healthy. A hub's port is published on the sidecar, which owns the namespace. A held service runs one copy: its copies would share the sidecar's namespace and its ports, so a `count` over 1 is refused. |
| kubernetes | An init container, `egress-rules`, applies the rules as root with `NET_ADMIN` and nothing else, and exits; a native sidecar, `egress` (an init container with `restartPolicy: Always`), serves as uid 61000 with no capability, and the app starts once its startup probe passes. The pod shares one PID namespace (`shareProcessNamespace: true`). A ValidatingAdmissionPolicy keeps `NET_ADMIN` to that init container. |
| kubernetes, `runtime: podman` | The same pod, with the sidecar, `egress`, as an ordinary container that runs `run`, since `kube play` does not run native sidecars, and without the shared PID namespace, which rootless podman cannot start under `--userns=nomap`. `kube play` starts the app beside the sidecar, not once it answers, so the `egress-rules` init container runs `hold`: until the sidecar has replaced its table and listens, nothing leaves and the app's lookups and connections are dropped, not refused, so the app sends them again. A held service's first lookup can take a few seconds longer for it. The sidecar cannot see the app's processes, so the deploy refuses a held service whose image runs as uid 61000 (below). |
| aws (ECS) | Refused, naming the service: Fargate gives a task no `NET_ADMIN`, so the rules cannot be applied. Use the kubernetes target on EKS. |

The rules container and the sidecar each get 128 MiB of memory (as request and limit on Kubernetes), whatever the
service's `memory` says, so a held app cannot grow the sidecar into the node's memory. Past it the sidecar is killed
and the service has no network until it restarts. The service itself still gets only the `memory` it names: with
none it has no limit, and on Kubernetes the app container has no request either.

A held service may not be named `egress` or `egress-rules`: on Kubernetes and podman those are its own pod's egress
containers, and a pod cannot hold two containers of one name.

The migration, the drain and the resume run the migrator's code, so each is held to the migrator's `egress` too. The app must not run as uid
61000, which the rules let out. The sidecar refuses to start while another process in the pod runs as 61000, and
exits when one appears, so an image whose own `USER` is 61000 (`ContainerUser` in the project) fails its health check
instead of running unheld. It sees the app's processes on compose and Kubernetes, where the app shares its PID
namespace, and not under `runtime: podman`, where rootless podman cannot start a pod that shares one under
`--userns=nomap`. There the deploy reads the `User` of each held service's image once it is built, and refuses the
service when that is uid 61000 or a name (which could be 61000), before anything is written: give the image a
numeric user (`ContainerUser`). That covers what the image says, not a process that switches to the uid later; the
app keeps every capability dropped and `no-new-privileges`, so it cannot switch on its own. On a cluster the admission policy also refuses any container but the
egress sidecar that asks for the uid (`runAsUser`).

`init` makes a service of every web or console project under the directory that references a `Trax.*` package,
leaving out test projects, and refuses to replace an existing file without `--force`. `init --target aws` adds a
`production` environment to fill in, and `init --target kubernetes` a `staging` one on the `try` profile with
Postgres in the cluster.

### Drain before a rollout

Replacing a host cuts off whatever it is running, and a starting hub fails every run still InProgress from before it
started. So every target drains the hosts before it replaces any and ends the drain after. The drain runs the new version's image once, inside
the cluster, the ECS network or the compose stack, the way the migration does, with `--trax-drain <timeout>`: it sets
a flag in the database that stops every host starting new work (the dispatcher dispatches nothing, the manifest
manager queues no scheduled run, no worker claims a job) and waits for what is busy to finish, runs and machine
instances alike. Nothing outside reaches the app to do it. Once the hosts are replaced, `--trax-resume` ends the
drain the deploy set. A drain an operator set is theirs: the deploy refuses while one is in force unless `--force`,
and its resume leaves one in place. A hub that starts leaves it in place: a drain a failed resume or a crashed deploy left behind ends with Resume
on the console's scheduler page, or lapses on its own once the roll's own time has passed after the drain finished
waiting (on Kubernetes ten minutes per Deployment for the roll and again for a rollback, plus ten; on ECS an hour;
on compose and podman ten minutes). A first deploy has nothing to drain and skips it. [Drain before a deploy](/docs/reference/drain-before-a-deploy) explains
what counts as busy and what to do when a deploy refuses; [TraxDrain](/docs/sdk-reference/configuration/trax-drain) has the
arguments.

```json
"production": { "target": "aws", "drainTimeout": "00:20:00" }
```

`drainTimeout` is how long the drain waits, per environment, as hours, minutes and seconds; `00:10:00` when left out,
and anything outside one second to one day is refused. Past it the drain ends itself and the deploy refuses, nothing
replaced, with the end of the drain's log, which lists what was still busy:

```text
The drain failed (BackoffLimitExceeded), so no service was moved to the new version. The end of its log, which names any work still busy:
  run 4182 Orders.Trains.IBillCustomerTrain (InProgress, since 2026-11-24 14:02:11Z, on orders-hub-7f9c)
  instance checkout/3f2a... checkout (Charging, effect charge in flight, since 2026-11-24 14:05:40Z)
```

Let the work finish or cancel it, raise `drainTimeout`, or deploy with `--force`, which replaces the hosts anyway and
keeps the drain until the deploy ends it after the roll. A new hub that starts while drained fails nothing at startup,
so what the old hosts still run gets their stop grace to finish. On Kubernetes, ECS and the podman runtime `--force` reaches the drain
itself; compose's file is run by you, so there set `TRAX_DRAIN_FORCE=true` for that one release.

With the drain done, a hub's new copy can start beside the old one: dispatch already copes with two hubs (claims use
`FOR UPDATE SKIP LOCKED`, the manifest manager an advisory lock), and the startup recovery finds nothing live to fail.
On Kubernetes and ECS the hubs overlap during the roll; in steady state a hub still runs one copy. The reasoning is
in `Trax.Cli/docs/adr/0007`.

### `--target compose`

Writes `compose.yaml` and `.env.example` beside `trax.deploy.json` (or into `--out`), for rootless podman
compose:

- `database`, Postgres 17, with the app's name as database and user;
- `rabbitmq`, only when a host connects to RabbitMQ;
- `migrate`, the image of the service that serves the API, started once with `--trax-migrate` before any service;
- `drain`, the same image with `--trax-drain <drainTimeout>` after `migrate`, while the old containers still run.
  `TRAX_DRAIN_FORCE` (in `.env.example`, `false`) forces it;
- each service, with `TRAX_MIGRATIONS=skip`, waiting for `migrate` and `drain` to finish, and `count` becomes
  `deploy.replicas`. A hub (a service that serves HTTP and runs the `api` or `scheduler` role, so runs as one) is
  published on `127.0.0.1` only, on its `port` or the first port from 8080 no other service names. No other service
  publishes a port, so a `port` on one is refused, and so are two services with the same `port`;
- `resume`, the same image with `--trax-resume` once every service has started, which ends the drain the deploy set.
  A hub that starts while drained leaves it in place.

`database` and `rabbitmq`, here and on Kubernetes and podman, and the Caddy edge and Tailscale sidecar of a tailnet
exposure, name their image by the digest of its multi-arch index (`docker.io/library/postgres:17@sha256:...`), so two
deploys of one file run the same images on an amd64 or an arm64 host. The digests are pinned in
`Trax.Cli/src/Trax.Cli/Deploy/Images/Dockerfile`, which Dependabot bumps weekly (Caddy and Tailscale to a new minor or
patch release too), and a trax renders the ones it was built with. A new major is bumped by hand: for Postgres and
RabbitMQ it is an upgrade of the data.

So deploying with a newer trax can restart Postgres and RabbitMQ. Postgres keeps its data on its volume; a restart
ends its open transactions, and the broker drops the lifecycle events it held. On Kubernetes a database or broker an
earlier deploy created is applied only once the hosts are drained, and under podman a release that restarts either
drains first, so no running work is cut off. Compose cannot order it that way, since the drain needs the database:
`compose up` replaces a database whose image changed before the drain runs, and work running then fails. Stop the
work first, or deploy a trax upgrade at a quiet time.

Every service drops every Linux capability and runs with `no-new-privileges`, `userns_mode: nomap` (the deploying
user's own uid is not mapped into the container, so an escape does not land as them) and `pids_limit`: the
service's `pids`, 512 when it names none. A service that names `memory` gets it as `mem_limit`, with `memswap_limit`
the same value so it gets no swap on top; one that names `cpus` gets `cpus`. Postgres runs in 1024 MiB and RabbitMQ
in 512 MiB unless the environment's `limits` say otherwise. Every Trax service and `migrate` runs with `read_only:
true` and a `tmpfs` on `/tmp`: a host writes nothing outside `/tmp`, so a file it writes anywhere else is an error,
not something that persists. Postgres and RabbitMQ keep a writable root. Postgres gets back `CHOWN`,
`DAC_OVERRIDE`, `FOWNER`, `SETGID` and `SETUID`, and RabbitMQ the same less `FOWNER`, which their entrypoints need to
take their data directories and drop to their own users. docker compose refuses `nomap`: an environment with
`"target": "compose", "engine": "docker"` writes the same stack without `userns_mode` (its header says so), and
`trax deploy --env <name>` writes it. `engine` is `podman` when left out, and so is the stack written without
`--env`. A compose environment takes no `settings` or `counts`: the stack reads its settings from the `.env` and
runs each service's `count`.

An environment's `limits` set the memory, CPU and pids of the services trax runs beside the app, by name:

```json
"home": {
  "target": "compose",
  "limits": {
    "database": { "memory": 4096, "cpus": 2, "pids": 1024 },
    "rabbitmq": { "memory": 768 }
  }
}
```

Only `database` and `rabbitmq` are names it takes; an app service's limits are in its own entry. A `rabbitmq` limit
when no host uses RabbitMQ is refused, since the stack runs none.

A service that names `egress` gets a sidecar, `<service>-egress`, running the egress image with `run`: as root with
`NET_ADMIN`, `SETUID` and `SETGID` it applies the rules, then gives up root and every capability before it serves
the resolver and the proxy. The service joins its network namespace with `network_mode: "service:<service>-egress"`,
waits for its healthcheck (`trax-egress ready`), and keeps every capability dropped. A hub's port is published on
the sidecar. `migrate` joins the migrator's sidecar the same way. The sidecar is listed with `tcp:database:5432`, and
`tcp:rabbitmq:5672` when a host uses RabbitMQ, beside the service's domains. If the sidecar restarts, the service's
namespace goes with it and the service has no network until it is restarted too, which compose does not do on its
own: nothing leaves, but nothing arrives either. See [Egress](#egress).

A release runs in three commands, which trax prints:

```bash
podman compose up -d migrate drain && podman compose wait drain && podman compose up -d
```

A plain `compose up` stops every container whose image changed before it starts any, so the old hub and workers
would be gone before the drain began, and a run in progress on them would be cut off. The first command migrates and
starts the drain while the old containers keep running; `compose wait` returns when the drain ends, with its exit
code, so a drain that refuses stops the release with every old container still serving. The last replaces the
services and runs `resume`.

Nothing is reachable from other machines until something in front of the stack (a reverse proxy, `tailscale serve`)
decides who may reach it.

Every password, setting and secret is `${NAME:?set NAME}`, so compose stops when one is missing; `.env.example`
lists them. No password is written into a connection string or a URI, so one holding `/`, `;` or `@` arrives
intact: the Postgres password is `PGPASSWORD`, which Npgsql reads when the connection string has none, and
RabbitMQ is `RabbitMq__Host`, `RabbitMq__UserName` and `RabbitMq__Password` (under the `rabbitMq` name in
`connectionStrings`), with no `ConnectionStrings__RabbitMq`. A host reads those with
`UseRabbitMq(builder.Configuration)` and `UseRabbitMqInvalidation(builder.Configuration, ...)`; see
[UseRabbitMq](/docs/sdk-reference/configuration/use-rabbit-mq#reading-the-broker-from-configuration). Images are
`<app>-<service>:${TRAX_IMAGE_TAG:-latest}`; `--build` builds each with
`dotnet publish -t:PublishContainer` under that name. A host that keeps its runs anywhere but Postgres is refused,
and so is a `compose.yaml` trax did not write.

### `--target aws`

An aws environment refuses a file in which any service names `egress`, even an empty list: Fargate gives a task no
`NET_ADMIN`, so the egress rules cannot be applied, and a security group filters by address, not by name. Deploy a
service that needs egress control to the kubernetes target on EKS. So a `production` aws environment, where every
service is otherwise held to its `egress`, is refused until it lists `"egress"` under `acceptUnenforced`, which says
in the file that its services can reach any host.

`trax deploy --env <name>` deploys one environment of `trax.deploy.json` to AWS, as two CloudFormation stacks: the
foundation `<app>-<name>-base` (the network, security groups, the database and its secret, the Cognito pool) and the
runtime `<app>-<name>` on top of it (the load balancer, CloudFront in `try`, the ECS cluster, roles, tasks and
services). The runtime reads what the foundation creates through parameters trax fills from the foundation's
outputs, not CloudFormation exports, so the foundation can change its database under a running app. A change that
would replace the network or its security groups under a running app (a different `network`, say) is refused before
anything changes: destroy the environment and deploy again. An
environment's name is lower-case letters and digits only, and never `base`, so no two apps share a stack name; trax also refuses a
stack whose `trax:app` tag names another app, or that has none, and one deployed before the split into two stacks
(destroy it and deploy again: the new database starts empty, production's final snapshot of the old one is restored
by hand, and a `try` environment loses its data and its users). Credentials come from the
standard AWS chain (a profile, SSO, the environment, a role); trax stores none, and what they must allow is in
[Deploy permissions](/docs/reference/deploy-permissions#aws-ecs). Nothing beyond the .NET SDK is
needed: the stack is CloudFormation that trax generates, and the images are built and pushed with
`dotnet publish -t:PublishContainer`.

```json
"environments": {
  "production": {
    "target": "aws",
    "profile": "production",
    "region": "us-west-2",
    "domain": "orders.example.com",
    "hostedZoneId": "Z0123456789ABC",
    "auth": { "kind": "cognito" },
    "settings": { "Storefront__Origin": "https://shop.example.com" },
    "counts": { "worker": 3 }
  },
  "staging": { "target": "aws", "profile": "try", "region": "us-west-2" }
}
```

| Key | Meaning |
|---|---|
| `profile` | `production`: a VPC with private subnets behind one NAT gateway, HTTPS on `domain` with an ACM certificate (HTTP redirects; TLS 1.2 or 1.3 under `ELBSecurityPolicy-TLS13-1-2-Res-PQ-2025-09`, which adds hybrid post-quantum key exchange for clients that offer it), Postgres 17 `db.t4g.small` Multi-AZ with deletion protection and a final snapshot, the load balancer's access logs and the VPC's flow logs (below). `try`: public subnets locked by security groups, no NAT, a `db.t4g.micro` deleted with the foundation, served on a CloudFront address with no domain. |
| `domain`, `hostedZoneId` | Production's host name. With the Route 53 zone, the certificate is validated and the name pointed at the load balancer by the stack; without it, CloudFormation waits for the validation record you add. |
| `network` | `vpcId`, `cidr`, two or more `publicSubnets` and `privateSubnets`: deploy into an existing VPC instead of creating one. |
| `databaseSecretArn` | A Secrets Manager secret holding a whole Postgres connection string: use an existing database instead of creating one. On RDS, it can verify the server with `SSL Mode=VerifyFull;Root Certificate=/app/trax/rds-global-bundle.pem`, the bundle every image carries. Off RDS, copy the server's CA into the app's publish output (it lands under `/app`) and name that path instead. |
| `databaseCidr` | With `databaseSecretArn`: the IPv4 range the existing database is in (`10.20.0.0/24`, or `10.20.0.5/32` for one address). The services may then reach port 5432 there alone. Without it they may reach 5432 at any address, since the stack cannot know where the database is: set it. Refused without `databaseSecretArn`, and as `0.0.0.0/0`. |
| `auth` | `{ "kind": "cognito" }` creates a user pool, an app client and an `Operator` group, and sets `Auth__Authority` and `Auth__Audience` (`authorityKey`, `audienceKey` rename them). In `production` the pool and the group have deletion protection and are kept when the foundation is deleted; see `destroy` below. `"mfa": "required"` requires an authenticator app at sign-in (`MfaConfiguration: ON`); the default, `optional`, lets each user choose. Required changes an existing pool in place, and a user with no authenticator is then sent to set one up at their next sign-in (Cognito's `MFA_SETUP` challenge): trax configures no sign-in page, so turn it on only once the app's sign-in handles that challenge (Amplify's `signIn` does, as `CONTINUE_SIGN_IN_WITH_TOTP_SETUP`), or users who have not set one up cannot sign in. It applies to a pool the stack creates, not to one a destroy kept and the stack only reads. Leave `auth` out to give an existing issuer in `settings`. |
| `settings` | A value for each name the file lists under `settings`. |
| `counts` | Copies per service here, over the file's `count`. |

A deploy:

1. refuses before anything is created when a listed secret has no value, or a host reports something the stack
   cannot give it (runs kept anywhere but Postgres, RabbitMQ, more than one API service, an API with no health
   check, more than one copy of the API or the scheduler);
2. pushes each service's image to the ECR repository `trax/<app>-<name>/<service>`, tagged with the time and the commit;
3. creates or updates the foundation, then the runtime with the migrate task on the new image, while the services
   stay where they are (a new stack's, and a service the stack does not run yet, at zero);
4. runs the migrate task (`--trax-migrate`) and stops if it does not exit 0;
5. on a stack that already runs, drains the hosts: the migrate task definition run with `--trax-drain <timeout>`,
   refusing with the end of its log when work is still busy at the timeout (see
   [Drain before a rollout](#drain-before-a-rollout));
6. rolls every service onto the new image at its count with the ECS circuit breaker on, which rolls a version back
   if it never gets healthy. The old and new tasks of a hub overlap (minimum healthy 100%, maximum 200%), which the
   drain makes safe;
7. ends the drain with the same task run with `--trax-resume`, after a failed roll too, and prints the address.

Every container stops within 120 seconds of SIGTERM (`StopTimeout`, the most Fargate allows), so the drain has to
finish before the roll; the stop only covers a host's own shutdown.

Each task is the smallest Fargate size that holds its service's `memory` and `cpus` (Fargate accepts only certain
pairs: `"memory": 3000` runs as half a vCPU and 3 GB, `"memory": 9000` as two vCPUs and 9 GB). A service that names
neither runs as half a vCPU and 1 GB, and plan prices each service at its own size. Every Trax container has a
read-only root filesystem and a scratch `/tmp` volume of the task's own, as on compose and Kubernetes. An aws
environment refuses `pids` on a service and `limits` (RDS is sized by the profile, and there is no broker to limit).

Every security group replaces the default allow-all egress: the services reach HTTPS and the database, the
database reaches nothing, and only the load balancer takes traffic from outside, on 443 and 80 in production and
from CloudFront alone in `try`. The database admits only the foundation's database client group, which every task
wears beside its own. The services connect to the database with `SSL Mode=VerifyFull`, checking its
certificate against the Amazon RDS CA bundle that `Trax.Effect.Data.Postgres` puts in every image at
`/app/trax/rds-global-bundle.pem`. Secrets reach a task by reference: the database password from the secret the stack
generates (never rotated, so a running task does not lose it), each app secret from `<app>-<name>/app/<NAME>`.

Production's HTTPS listener sets `Strict-Transport-Security: max-age=31536000; includeSubDomains` on every answer,
over whatever the app sent: a browser that has reached the domain over HTTPS refuses plain HTTP to it, and to every
subdomain of it, for a year. Do not deploy production on a domain one of whose subdomains must still serve plain
HTTP.

Production also keeps two security logs, each for 90 days. The load balancer writes its access logs to an S3 bucket
the runtime creates: every public access blocked, encrypted with S3-managed keys (the only encryption Elastic Load
Balancing writes to), reached over TLS alone, writable only by Elastic Load Balancing's log delivery for a load
balancer of this account and region, under `alb/AWSLogs/<account>/`. The VPC the foundation creates sends its flow
logs (every accepted and rejected flow) to a CloudWatch Logs group, written with a role only VPC Flow Logs may
assume, and only for a flow log of this account in this region. A VPC given in `network` is its owner's to log. Both
outlive the stacks: `destroy` names them and leaves them to expire, so the logs of an environment are still there
after it is gone; CloudFormation names them, so the next deploy creates new ones rather than colliding. They cost
by volume (S3 storage, and CloudWatch Logs ingestion and storage), which `plan` does not price. A web application
firewall is not deployed, for its fixed monthly cost; for a production app open to the internet, attach an AWS WAF
web ACL with the AWS managed rule groups to the load balancer yourself.

In `try`, CloudFront talks to the load balancer over plain HTTP, since the load balancer has no certificate
without a domain. That hop is inside AWS's network but not encrypted, and the app sees `http` as the scheme. Use it
to evaluate, not for data you would not send unencrypted. The load balancer's security group admits CloudFront's
addresses, which every distribution shares, so the listener also wants a header only this distribution sends:
CloudFront adds `X-Trax-Origin-Verify` to every request it forwards, with a value Secrets Manager generates in the
runtime stack, and the listener forwards only a request carrying it and answers anything else with a fixed 403. The
value is resolved into the distribution and the listener rule, so anyone who may read either sees it, and it
crosses the unencrypted hop; it proves where a request came from, not who sent it.

The roles AWS services assume carry the confused-deputy conditions each service documents. A task role is
assumed by ECS only for this account (`aws:SourceAccount`) and a resource of it in this region
(`aws:SourceArn` `arn:aws:ecs:<region>:<account>:*`; ECS does not support naming one cluster). The execution role
keeps the trust policy ECS documents for it, with no condition: ECS documents none there, and a role ECS cannot
assume stops every task at start.

```bash
trax deploy plan --env production        # write both stacks' templates to .trax/deploy/aws/, count what each creates and the idle cost
trax deploy secret set Stripe__ApiKey --env production   # from standard input, or asked for without echo
trax deploy secret list --env production
trax deploy --env production
trax deploy status --env production
trax deploy logs hub --env production --follow          # or migrate
trax deploy destroy --env production     # asks you to type <app>-<name>; --delete-data also deletes the user pool, images and secrets
```

`destroy` deletes the runtime, then turns a production database's deletion protection off and deletes the
foundation; the database leaves a final snapshot, which RDS keeps until you delete it. Production's access-log bucket
and flow-log group are kept too, named in what `destroy` prints, and `--delete-data` leaves them: their entries
expire after 90 days, and to remove them sooner empty and delete the bucket and delete the log group yourself. It refuses, deleting
nothing, when the foundation's network holds a network interface trax did not create (an EKS cluster's, say), and
lists them. A secret `--delete-data` deleted can be recovered for seven days, and
`secret set` restores it with the new value, so the environment can be deployed again the same day.

`secret set` and `secret list` work on aws environments and on kubernetes environments on EKS (with an `aws` block,
[below](#on-eks)), whose pods read the same Secrets Manager secrets. On any other kubernetes environment they are
refused, pointing at `kubectl` and the Secret `<app>-<env>`; on a compose environment they are refused too, since
its values come from `.env`.

A production Cognito user pool outlives `destroy`, with its users, their MFA and their groups. `destroy` records
its id in the SSM parameter `/<app>-<name>/user-pool` and prints it with the number of users in it, and the next deploy
of that environment signs in against that pool instead of creating one, so the `sub` claims stored with the data
still match. With `--delete-data`, `destroy` deletes the pool, every user in it, and the record. A `try`
environment's pool is deleted with its foundation.

### `--target kubernetes`

`trax deploy --env <name>` on an environment with `"target": "kubernetes"` applies it to the cluster the current
kubeconfig context names, with the Kubernetes .NET client: no `kubectl`, no Helm. trax never creates a cluster.

```json
"environments": {
  "staging": {
    "target": "kubernetes",
    "profile": "try",
    "namespace": "orders-staging",
    "registry": "ghcr.io/acme",
    "database": { "inCluster": true },
    "settings": { "Auth__Authority": "https://issuer.example.com", "Auth__Audience": "orders" },
    "counts": { "worker": 3 }
  },
  "production": {
    "target": "kubernetes",
    "database": { "secret": "orders-db", "key": "connection" },
    "settings": { "Auth__Authority": "https://issuer.example.com", "Auth__Audience": "orders" }
  }
}
```

| Key | Meaning |
|---|---|
| `profile` | `production` (the default) or `try`. Only `try` may run Postgres or RabbitMQ in the cluster. The predicate is the profile, not the kind of cluster: a `try` environment on a managed cloud cluster may, a `production` one on k3s may not. |
| `runtime` | `cluster` (the default): applied to the current kubeconfig context. `podman`: written for one host to run under systemd, below. |
| `namespace` | The namespace the app goes in; `<app>-<env>` when left out. trax creates it when it does not exist. |
| `registry` | Where images are pushed and pulled from (`ghcr.io/acme`), as `<registry>/<app>-<service>:<tag>`, with the login docker or podman holds for it. A deploy runs each image by the digest its push reported (`<registry>/<app>-<service>@sha256:...`), not by its tag, so what runs is what this deploy built even if someone who may push to the registry moves the tag; `plan`, which pushes nothing, shows the tag. Without one, images are built into the local container runtime as `<app>-<service>:<tag>` with `imagePullPolicy: IfNotPresent`, for a cluster whose nodes read that runtime. kind is not supported at all: its nodes are containers, so its pods cannot have the user namespace every Trax pod asks for (`hostUsers: false`), and a deploy stops saying so once the node has failed to create a pod three times. |
| `database` | Required: every kubernetes environment names its database, and a `production` one names a Secret. `{ "secret": ..., "key": ... }`: an existing Secret in the namespace holding the whole Postgres connection string, read as `ConnectionStrings__<trax name>`. Or `{ "inCluster": true }`: Postgres 17 as a StatefulSet of one with a 1Gi volume and a headless Service, refused under `production`. |
| `settings` | A value for each name the file lists under `settings`, written into the manifests as plain values. |
| `counts` | Copies per service here, over the file's `count`. |
| `exposure` | What reaches the hub from outside the cluster. Left out, nothing does. `tailnet`: only the people and devices on your tailnet, through the Tailscale operator, below. `public` is not offered yet and is refused, as is any other value. Refused on `aws` and `compose` environments, which serve through their own load balancer and loopback port. |
| `tailnet` | With `"exposure": "tailnet"` only. `hostname`: the hub's machine name on the tailnet, `<app>-<env>` when left out. `operatorNamespace`: the namespace the Tailscale operator runs its proxies in, `tailscale` when left out; refused under podman. |
| `acceptUnenforced` | Protections this environment's target cannot enforce that a `production` deploy goes ahead without, by name. Without the name such a deploy refuses; a `try` deploy goes ahead and says what it leaves open. Two names are taken: `network-isolation`, under podman on netavark before 1.7, where the app's network is kept apart from other Trax stacks only (below), and `egress`, on an aws environment only, whose services ECS cannot hold to an `egress` list. Any other name is refused, and so is `egress` off aws. |

What it applies, in this order:

1. the namespace, unless it exists, once the Secret check has passed;
2. when a service names `egress`, the ValidatingAdmissionPolicy and binding that hold the namespace (below);
3. the network policies, before anything they protect (below);
4. in a `try` environment, Postgres (when `inCluster`) and RabbitMQ (when a host uses it, as a Deployment of one;
   refused in `production`, since trax cannot name an existing broker yet), waiting for each to be ready;
5. the migrate Job `<app>-migrate-<tag>`, a new one each deploy since a Job cannot be changed: the image of the
   service that serves the API, run with `--trax-migrate`, `backoffLimit: 0`, kept a day after it finishes. If it
   fails, trax prints the end of its log and stops; no Deployment is touched;
6. with `"exposure": "tailnet"`, a new proxy secret in the Secret `<app>-<env>-tailnet` (below);
7. when any service already runs, the drain Job `<app>-drain-<tag>`: the same image run with `--trax-drain
   <drainTimeout>`, `backoffLimit: 0`, waited on for its timeout plus five minutes. If it fails, trax prints the end
   of its log, which lists what was still busy, and stops; no Deployment is touched (see
   [Drain before a rollout](#drain-before-a-rollout));
8. each service as a Deployment with `TRAX_MIGRATIONS=skip`. A hub (it serves HTTP and runs `api` or `scheduler`)
   runs one copy and rolls with `maxSurge: 1` and `maxUnavailable: 0`: the new hub starts beside the old one and the
   old one stops only once the new one is ready, so the API stays up. Its pod sleeps ten seconds in `preStop` (the
   kubelet's `sleep` action, so the image needs no shell) so the Service stops routing to it before it is signalled.
   Workers roll at their count. Every Trax pod gets `terminationGracePeriodSeconds` of the drain's timeout plus those
   ten seconds, which only matters after `--force`. A hub also gets a ClusterIP Service on port 8080, and every
   service that reports a health endpoint gets readiness and liveness probes on it. With `"exposure": "tailnet"`,
   the edge and the operator's Ingress too;
9. waits for each Deployment to roll out: every copy updated and available, within ten minutes. Each Deployment has
   `progressDeadlineSeconds: 300`, so a rollout that makes no progress for five minutes (a crash loop, an image that
   never passes readiness) ends the wait as soon as the cluster marks it, not at ten minutes;
10. the resume Job `<app>-resume-<tag>` (`--trax-resume`), after a rollback too. If it fails the deploy still stands
   and says so: the drain it left behind ends with Resume on the console's scheduler page, or lapses on its own. A
   hub that starts leaves it in place.

A Job or a rollout whose pod can never start ends its wait at once rather than at its deadline, saying why: an image
it cannot pull, a Secret key it cannot read, a node that cannot give it a user namespace of its own. So does a pod no
node can take, once the scheduler has left it unplaced for two minutes (time enough for a cluster autoscaler to add
a node), with the scheduler's reason: `its pod cannot be scheduled: 0/1 nodes are available: 1 Insufficient cpu`.
The `cpus` and `memory` of every service are requests as well as limits, and a deploy briefly runs a second hub and
the migrate and drain Jobs beside them, so a cluster needs room for those on top of what the app runs.

When a service does not roll out, the deploy puts every service back as it was before it started, as ECS's circuit
breaker does: each Deployment that existed gets its earlier spec applied again (the pod template, the copies and the
strategy it had) and is waited on, and one this deploy created is deleted. The error names the service that failed
and ends with what was done. The migration is not undone: the version before it served while it ran, so it must
already work on the new schema. A first deploy has nothing to go back to and is left as it is. If the rollback itself
does not roll out, the error says the services are in between versions. A deploy you interrupt (Ctrl-C) is not rolled
back, and its drain is not ended: it lapses once the roll and a rollback could have run (ten minutes per Deployment
for each, plus ten, after the drain finished waiting), or Resume on the console's scheduler
page ends it. Restarting a hub does not.

Services, Deployments and the StatefulSet are applied server-side under the field manager `trax`. Every object
carries `app.kubernetes.io/name`, `app.kubernetes.io/part-of: <app>`, `app.kubernetes.io/managed-by: trax` and
`trax/app: <app>`. A namespace labelled for another app is refused, and so is an object in it labelled for another
app or one trax would apply over that has no `trax/app` label. A namespace with no label (one you made with
`kubectl` to hold the Secret) is used.

Every container runs under the same limits compose gives it: every capability dropped and only Postgres's own added
back, `allowPrivilegeEscalation: false`, `seccompProfile: RuntimeDefault` (and the
`container.seccomp.security.alpha.kubernetes.io/<container>: runtime/default` annotation, which `podman kube play`
reads in its place), `runAsNonRoot` for every Trax container, RabbitMQ as its image's own user (999) with no
capability at all (started as root, its readiness probe can write the Erlang cookie as root before the server, which
then cannot read it), the service's `memory` as both request and limit, and
a pod with `hostUsers: false`, no service account token and no service links. A service's `memory` and `cpus`
are its request and its limit, both the same; one that names neither has no request or limit. Every Trax container
has `readOnlyRootFilesystem: true` and an `emptyDir` mounted on `/tmp`. Kubernetes has no per-container pids limit
(the node's `podPidsLimit` applies), so a service or `limits` entry that names `pids` is refused. `limits.database`
applies to Postgres when it runs in the cluster and is refused otherwise; `limits.rabbitmq` applies to RabbitMQ and
is refused when no host uses it.

A pod whose service names `egress` gets two init containers before the app. `egress-rules` runs the egress image's
`rules` as root (`runAsUser: 0`) with every capability dropped but `NET_ADMIN`, read-only, and exits once the rules
are in place. `egress` runs `serve` as uid 61000 with no capability and `restartPolicy: Always`, which makes it a
native sidecar (Kubernetes 1.29 and later): it starts before the app, the app starts once its startup probe
(`trax-egress ready`) passes, and it runs beside the app for the pod's life. Both read `TRAX_EGRESS_ALLOW`: the
service's domains, then `tcp:database:5432` when Postgres runs in the cluster and `tcp:rabbitmq:5672` when RabbitMQ
does. An existing database is allowed by the hosts of the connection string in its Secret, passed to both as
`TRAX_EGRESS_POSTGRES` by `secretKeyRef`, so its address is written nowhere new. That allows the address, not the
database: point it at a database on an address of its own, not a shared pooler that serves other customers
([the egress image](/docs/reference/egress-image#the-list)). The migrate, drain and resume Jobs'
pods are held to the migrator's egress the same way, so they still reach the database; the native sidecar stops
when the Job's container does.

The network policies decide what may reach a pod, the egress what may leave it, and the two do not overlap: the
egress proxy connects from the pod's own address, so the in-cluster database's policy admits a held hub exactly as
it admits one that is not held. A tailnet exposure's edge is not a service of the app and is never held; its own
network policy is what limits it.

Pod Security's `baseline` level refuses `NET_ADMIN` on every container, init containers included, so a namespace
with egress cannot be held by it. trax applies a ValidatingAdmissionPolicy and its binding instead, both named
`trax-egress-<namespace>` and bound to that namespace alone (cluster-wide objects, so the deploying identity needs
to create them; Kubernetes 1.30 or later). On every pod created or changed there, an ephemeral container added with
`kubectl debug` included, it refuses:

- a container or ephemeral container that adds a capability outside the `baseline` set (`NET_ADMIN` among them);
- an init container that adds one, unless it is named `egress-rules`, runs exactly the egress image trax rendered
  (by digest) with its own entrypoint and the one argument `rules`, is not a sidecar, and adds `NET_ADMIN` and
  nothing else. When the services ran another egress image before (after a trax upgrade or an `egressImage`
  change), the deploy allows that one too until the services have rolled, so the old version's pods can still be
  created during the roll and on a rollback. A roll that succeeds narrows it to the new image; one that rolls back
  leaves both until the next deploy;
- a privileged container, and a pod on the node's network, PID or IPC namespace;
- a pod or container that sets `runAsUser: 61000`, the uid the egress rules let out, other than the `egress`
  sidecar trax rendered;
- in a pod held to an egress list (one with the `egress-rules` init container), any container, init and ephemeral
  ones included, that does not set `allowPrivilegeEscalation: false` and drop `SETUID` and `SETGID` (or `ALL`), or
  adds either back. A process that can change its uid could become 61000 after admission. Every container trax
  renders already does; for `kubectl debug` use `--profile=restricted`. Pods that are not held, such as Postgres in
  the cluster, whose entrypoint needs `SETUID`, are not affected.

A deploy refuses the policy or binding when another app wrote it, or something other than trax did. `destroy`
deletes both. A deploy that no longer has a service with `egress` leaves them in place: they still refuse
`NET_ADMIN` to everything but the egress rules.

trax writes no secret value into a manifest. Each name under `secrets`, and `POSTGRES_PASSWORD` and
`RABBITMQ_PASSWORD` when Postgres or RabbitMQ run in the cluster, is read by `secretKeyRef` from one Secret,
`<app>-<env>`, in the namespace. Before applying anything, even the namespace, a deploy checks that Secret (and the
database's, when the environment names one) holds every key it needs, and refuses naming the missing ones. Create
the namespace and the Secret yourself:

```bash
kubectl create namespace orders-staging
printf 'POSTGRES_PASSWORD=%s\n' "$(openssl rand -hex 24)" > orders-staging.env
$EDITOR orders-staging.env                # add Stripe__ApiKey=..., one KEY=value line each
kubectl create secret generic orders-staging -n orders-staging --from-env-file=orders-staging.env
rm orders-staging.env
```

The values go through a file rather than `--from-literal`, which would leave them in your shell's history and in
the process list.

Every pod in the namespace refuses connections unless a network policy admits them. trax applies `<app>-deny`, which
selects every pod and admits nothing, and `<app>-within`, which lets the app's own pods (`trax/app: <app>`) reach
each other: the hubs, Postgres and RabbitMQ accept only the app's pods, not any other pod in the cluster. The
policies limit what comes in, not what goes out. They need a network plugin that enforces NetworkPolicy (Calico,
Cilium, the VPC CNI with its network policy agent on EKS, k3s's built-in policy controller); on one that does not, they are
accepted and ignored, and nothing says so, except on a tailnet deploy, which refuses it (below).

Without an `exposure`, reach a hub with `kubectl port-forward -n orders-staging service/hub 8080`.

#### Exposed on a tailnet

`"exposure": "tailnet"` puts the hub on your tailnet and nowhere else: no LoadBalancer, no NodePort, no Ingress but
the Tailscale operator's. The cluster needs the [Tailscale Kubernetes
operator](https://tailscale.com/kb/1236/kubernetes-operator) installed, with its OAuth client, and MagicDNS and HTTPS
certificates turned on for the tailnet. trax does not install it and writes no Tailscale credential: the operator
holds its own.

```json
"staging": {
  "target": "kubernetes",
  "exposure": "tailnet",
  "tailnet": { "hostname": "orders" },
  "database": { "secret": "orders-db", "key": "connection" }
}
```

Beside the app it renders:

- the ConfigMap, Deployment and Service `tailnet`: Caddy (`caddy:2.11.9` by its index digest) as an unprivileged
  user with every capability dropped and a read-only root, which forwards every request to the hub and sets
  `Trax-Proxy-Secret` on it, replacing any copy the caller sent. This edge exists because Tailscale serve, which the operator's proxy runs,
  fills in who the caller is but cannot add a header of its own;
- the Ingress `tailnet` with `ingressClassName: tailscale` and the edge as its backend, which the operator turns into
  a proxy pod on the tailnet at `https://<hostname>.<tailnet>.ts.net`;
- the policy `<app>-tailnet`, which admits to the edge only the operator's proxy pod for that Ingress (by the labels
  the operator gives it, `tailscale.com/parent-resource: tailnet` and the rest, in `operatorNamespace`), and
  `<app>-tailnet-hub`, which admits the edge to the hub. The edge is left out of `<app>-within`, so it reaches
  nothing else;
- on the hub only: `Trax__Deploy__Exposure=tailnet`, and `Trax__Deploy__ProxySecret` read from the Secret
  `<app>-<env>-tailnet`.

Before anything else runs, right after the policies, a tailnet deploy proves the network plugin enforces them: it
starts `tailnet-canary`, Caddy answering on 8081 with the edge's labels, so `<app>-tailnet` admits only the operator's
proxy to it, and `tailnet-control`, the same without the edge's labels, which `<app>-within` admits the app's pods to.
It then runs the Job `<app>-tailnet-probe-<tag>` from one of the app's own pods, which must reach the control and
fail to reach the canary three tries in a row within a minute. The control is what makes a refusal mean something:
a probe that cannot connect anywhere (no `wget`, a wrong port, a proxy in the way) fails too. If the probe gets
through to the canary, or never reaches the control, the deploy stops, nothing is exposed, and the error ends with
the probe's log: the edge vouches for whoever reaches it, so a plugin that ignores NetworkPolicy would let any pod in
the cluster sign in as anyone. The listeners and their Services are deleted either way; the Job is kept a day. A service named `tailnet`, `tailnet-canary` or `tailnet-control` is refused in a tailnet environment, since the deploy
applies its own objects under those names.

trax writes that Secret itself, with a new random value on every deploy (32 bytes, base64url), after the drain and
before the services, so a deploy refused before the roll leaves the value the running pods have; the hub and the edge both restart onto it in the same rollout, so for those seconds a
signed-in request is anonymous. A deploy that rolls back writes the value it replaced back before it restores the
Deployments, so the old hub and the edge put back beside it hold the same one. A Secret of that name that trax did
not write is refused. Workers and the migrate
Job never see it.

A hub that signs people in by tailnet identity
([`AddTraxTailscaleAuth`](/docs/sdk-reference/api-auth/add-trax-tailscale-auth)) is refused, before anything is
built, everywhere else: on an environment without `"exposure": "tailnet"`, on any service but the exposed hub, on
`compose` and on `aws`. A tailnet exposure serves one hub; an app with two is refused. Why the trust is built this
way is in [Tailnet sign-in](/docs/security/tailnet-sign-in).

The operator's HA mode (a `ProxyGroup`) labels its pods differently and is not supported: the policy would admit
nothing.

```bash
trax deploy plan --env staging       # write the manifests under .trax/deploy/kubernetes/<app>-<env>/, without a cluster (on EKS, the foundation's template too)
trax deploy --env staging
trax deploy status --env staging
trax deploy logs hub --env staging --follow   # or migrate, database, rabbitmq, tailnet (the edge)
trax deploy destroy --env staging    # asks for the namespace's name; --delete-data also deletes the database's volume
```

`destroy` deletes the app's Deployments, StatefulSet, Jobs, Ingress, Services, ConfigMaps and network policies in the
namespace, the Secret `<app>-<env>-tailnet` that trax wrote, and the egress policy and binding when trax wrote them for
this app. It keeps the namespace, the app's Secret, and an
in-cluster database's volume, which the next deploy uses again; `--delete-data` deletes the
volume and every row in it.

#### On EKS

An `aws` block puts a kubernetes environment on an EKS cluster you created; trax never creates one. trax deploys the
same AWS foundation the ECS runtime gets (network, private encrypted RDS Postgres, Secrets Manager) beside it, and
the pods read their secrets from Secrets Manager with a role of their own, so no secret value becomes a Kubernetes
Secret.

```json
"staging": {
  "target": "kubernetes",
  "profile": "try",
  "aws": {
    "region": "us-east-1",
    "cluster": "apps",
    "network": { "vpcId": "vpc-0abc", "cidr": "10.0.0.0/16", "privateSubnets": ["subnet-1", "subnet-2"] }
  },
  "settings": { "Auth__Authority": "https://issuer.example.com", "Auth__Audience": "orders" }
}
```

| Key | Meaning |
|---|---|
| `aws.region`, `aws.cluster` | The EKS cluster. Required. The current kubeconfig context must be it (`aws eks update-kubeconfig --region us-east-1 --name apps`): before changing anything, a deploy asks EKS for the cluster's endpoint and refuses a context whose server is another. |
| `aws.network` | The cluster's VPC and at least two private subnets, which the database goes in; public subnets are not needed. Without it the foundation creates the VPC: the first deploy deploys only the foundation and says where to create the cluster, and the next one deploys the app. |
| `aws.databaseAccess` | `pods` (the default): Security Groups for Pods gives the app's pods, and only them, the group the database admits, beside the cluster's own. The cluster needs the VPC CNI with `ENABLE_POD_ENI` and nodes that support pod ENIs. `nodes`: the database admits the cluster's security group instead, so every pod on those nodes reaches it; choose it only for a cluster that runs nothing else. |

`database` and `registry` are refused: the database is the foundation's, and the images go to the environment's
ECR repositories (`trax/<app>-<env>/<service>`). RabbitMQ is refused until trax can name a broker.

What a deploy does, in order, changing nothing until every check passes:

1. each host must report `aws-secrets` in its export: it references `Trax.Effect.Configuration.Aws` and calls
   [`AddTraxAwsSecretsAsync`](/docs/sdk-reference/configuration/add-trax-aws-secrets) before it is built;
2. the cluster must be `ACTIVE`, the context its, and its VPC the one named;
3. every name under `secrets` must have a value in Secrets Manager (`trax deploy secret set <name> --env staging`);
4. the images are pushed to ECR;
5. the foundation stack `<app>-<env>-base` is created or updated, with a role the pods assume through EKS Pod Identity
   (the cluster needs the Pod Identity Agent add-on), allowed to read only the database's secret and
   `<app>-<env>/app/*`, and for each service that names its `secrets` a role of its own allowed only the database's
   secret and those. Each role trusts Pod Identity only for its own service accounts in the environment's namespace
   on the named cluster (the `eks-cluster-arn`, `kubernetes-namespace` and `kubernetes-service-account` session tags
   Pod Identity sets), so do not turn session tags off on the associations. Then one Pod Identity association per
   service account, binding it to its service's role, and an interface VPC endpoint for
   Secrets Manager in the service subnets. The endpoint's policy lets only this account's principals read this
   account's secrets (`secretsmanager:GetSecretValue`), its security group admits 443 from the VPC's range, and its
   private DNS is off, so other workloads in the VPC keep the public endpoint and a second environment in the same
   VPC can add its own. Its subnets must be in different availability zones;
6. the manifests are applied as on any cluster, with a ServiceAccount per service and, under `pods`, the
   SecurityGroupPolicy. Each container is given the database's address with no password,
   `Trax__AwsSecrets__<n>__...` entries that tell `AddTraxAwsSecretsAsync` where to read the password and each
   secret, and `AWS_ENDPOINT_URL_SECRETS_MANAGER`, the endpoint's own name (it resolves to the endpoint's private
   addresses), so the AWS SDK reads them through the endpoint.

A service that names `egress` on EKS is allowed, beside its domains, the foundation's database by its address
(`tcp:<rds address>:5432`), the EKS Pod Identity agent its role's credentials come from (`tcp:169.254.170.23:80`),
and the foundation's Secrets Manager endpoint (`tcp:<endpoint name>:443`), never Secrets Manager's public name,
whose addresses serve every AWS account. Instance metadata (`169.254.169.254`) stays out of
reach. Security Groups for Pods and egress work together: the group decides what the pod's address may reach in the
VPC, the egress what the app inside it may.

`plan --env <name>` on EKS writes the manifests and, beside them, the foundation's CloudFormation template,
`<app>-<env>-base.template.json`. It reaches neither the cluster nor AWS, so the values a deploy reads from the
foundation (the database's address, the pod role, the Secrets Manager endpoint) appear as placeholders such as
`<foundation DatabaseAddress>`.

`destroy` deletes the app's objects in the namespace, then the foundation as on ECS: production's database leaves a
final snapshot, and `--delete-data` also deletes the images and the app's secrets.

The deploying identity needs both AWS permissions and Kubernetes RBAC here; [Deploy permissions](/docs/reference/deploy-permissions#kubernetes-on-eks)
lists them.

#### On one host, under podman

`"runtime": "podman"` runs the same manifests on one host with no cluster: `podman kube play` under a Quadlet `.kube`
unit per pod, which systemd starts at boot and restarts when it dies. compose stays beside it.

```json
"home": {
  "target": "kubernetes",
  "runtime": "podman",
  "profile": "try",
  "database": { "inCluster": true },
  "settings": { "Auth__Authority": "https://issuer.example.com", "Auth__Audience": "orders" }
}
```

`trax deploy --env home` asks each host what it needs, then refuses, naming them, while the `.env` beside
`trax.deploy.json` lacks a value for any key the Secret needs (`POSTGRES_PASSWORD`, `RABBITMQ_PASSWORD` when a host
uses RabbitMQ, each name under `secrets`, and the database's `key` when it names one). Then it builds the images into
this host's podman as `localhost/<app>-<service>:<tag>` and writes:

- under `.trax/deploy/podman/<app>-<env>/`: a YAML file and a `.kube` unit for each pod, the migration's, the
  drain's and the resume's YAML, and a `.network` unit, `<app>-<env>`, that every pod joins. None of them holds a secret value;
- `~/.config/trax/<app>-<env>/secret.yaml` (or under `$XDG_CONFIG_HOME`), mode 0600 in a 0700 folder: the
  Secrets with their values from `.env`, which each unit plays before its pod. It is never written beside the
  project.

Both paths go unquoted into the units and the commands it prints, so a project directory or config home with
anything but letters, digits and `/ . _ - + @ , : = ~` in it (a space, a quote, `$`, `%`) is refused before
anything is written.

trax reads that `.env` itself, more simply than compose does: one `NAME=value` per line, the name and the value trimmed of surrounding
spaces, blank lines and lines starting with `#` skipped, and an `export ` before the name allowed. A value wrapped in
matching single or double quotes is taken without them, and nothing else about it changes: no escape (`\n` stays two
characters), no `${VAR}` expansion, and a `#` after the value is part of it. A value cannot span lines. A line with no
`=`, or nothing before it, is skipped, and a name given twice takes its last value.

It starts nothing. It prints the commands that do:

```bash
mkdir -p ~/.config/containers/systemd && cp .trax/deploy/podman/orders-home/*.{kube,network} ~/.config/containers/systemd/
systemctl --user daemon-reload
systemctl --user restart orders-home-database.service orders-home-hub.service orders-home-reports.service orders-home-worker.service
```

Later releases restart only what changed. trax compares the files it is about to write with the ones the last
deploy left in `.trax/deploy/podman/<app>-<env>/`: a unit whose own `.kube` or pod YAML changed restarts, and so does
the unit that runs a changed migration. A release that changes only the app's images leaves Postgres and RabbitMQ
running and says so:

```text
/usr/bin/flock ~/.config/trax/orders-home/secret.lock /usr/bin/podman kube play --replace ~/.config/trax/orders-home/secret.yaml && /usr/bin/podman kube play --replace --userns=nomap --network orders-home .trax/deploy/podman/orders-home/orders-home-migrate.yaml && test "$(/usr/bin/podman wait orders-home-migrate-pod-migrate)" = 0 && /usr/bin/podman kube play --replace --userns=nomap --network orders-home .trax/deploy/podman/orders-home/orders-home-drain.yaml && test "$(/usr/bin/podman wait orders-home-drain-pod-drain)" = 0 && { systemctl --user restart orders-home-hub.service orders-home-reports.service orders-home-worker.service; /usr/bin/podman kube play --replace --userns=nomap --network orders-home .trax/deploy/podman/orders-home/orders-home-resume.yaml && /usr/bin/podman wait orders-home-resume-pod-resume >/dev/null; }; ...
The migration runs first, then the drain stops every host starting new work and waits for what is busy; the restart, then the end of the drain, run only once both exit 0. ...
Unchanged, left running: orders-home-database.
Each restarted service stops before its new version starts, so it is down for that moment; for no downtime, deploy to a cluster.
```

A release that restarts one of the app's own units drains first, as above: systemd stops a unit before anything in
it could run, so the drain is a pod of its own. The migrate pod runs before it, as on every other target, so the drain
runs on the schema it was built for, and the restart and the resume pod after it are chained to both exiting 0, so a
failed migration or a refused drain never ends a drain this release did not set. Past the timeout
`podman logs orders-home-drain-pod-drain` lists what was still busy; `--force` writes the drain pod to roll anyway.
A first release, or one that restarts only Postgres or RabbitMQ, does not drain. A changed network or changed
Secrets restart every unit, since each unit plays the Secrets before its pod; every play holds
`secret.lock` beside them, since units that start together would otherwise replace one Secret over each other. A service
the stack no longer has (RabbitMQ after the last host stops using it, say) is stopped and its unit removed. A
restarted unit stops its pod before the new one starts, so a release here always has a moment without that service;
for none, deploy to a cluster, one machine included (see [one machine, no downtime](/docs/reference/deploy-to-one-machine-with-no-downtime)).

With `"exposure": "tailnet"` the hub is published on no host port. A pod of its own, `<app>-<env>-tailnet`, runs
beside it instead: Tailscale (`tailscale/tailscale:v1.104.7` by its index digest) in userspace networking, so it
needs no capability and no `/dev/net/tun`, which joins the tailnet as `tailnet.hostname` and serves HTTPS to the edge; and the same Caddy
edge, listening only on a Unix socket in that pod, which passes to the hub by its name on the app's network. In
userspace networking tailscaled hands any tailnet connection that serve does not take to `127.0.0.1` on the same
port, so nothing in that pod listens on TCP, and the hub, in another pod, is not on its loopback. A container on the
network that reaches the hub directly has no proxy secret. Tailscale runs as uid 65533, is held to no egress list, and
keeps its node key on the claim `<app>-<env>-tailscale`, so a restart is the same machine. Give it an auth key in
`.env` as `TAILSCALE_AUTH_KEY` (from the admin console's Keys page; a reusable, pre-approved key, tagged if you want
the device owned by a tag), which goes into the Secret with the rest and is read only by Tailscale. trax never
creates one. Each deploy also writes a new proxy secret to `~/.config/trax/<app>-<env>/tailnet.next.yaml`, mode
0600, and the printed restart step moves it onto `tailnet.yaml`, which only the hub's unit and the tailnet unit play.
A drain that refuses stops the install before the move, so a unit that restarts on its own meanwhile still reads the
secret its peer runs with. The tailnet unit `Requires=` the hub's, so it restarts whenever
the hub does and the two always hold the same secret.

What differs from a cluster, and why:

| On a cluster | Under podman |
|---|---|
| A namespace per environment | A network per environment; every pod's name starts with `<app>-<env>`, since podman's pod names are global. `namespace` and `registry` are refused. |
| A Service in front of each hub, Postgres and RabbitMQ | No Service: on the network each container answers by its own name (`database`, `rabbitmq`), the name a Service gives it, so the connection strings are the same. A hub with a `port` is published on `127.0.0.1:<port>`. |
| Readiness and liveness probes on the health endpoint | None. `kube play` runs an `httpGet` probe as `curl` inside the container, which a Trax image does not have, so a liveness probe would restart the hub every few dozen seconds, and with it the startup recovery that fails its live runs. Nothing routes on readiness; check `/trax/health` from outside. |
| Postgres as a StatefulSet | A Deployment of one on a claim, which podman keeps as the named volume `<app>-<env>-data`; `kube play` has no StatefulSet. |
| A migrate Job the deploy waits on | The migration runs in the migrator's unit before its pod starts (after waiting up to two minutes for this host's Postgres), and fails the unit unless it exits 0, printing the end of its log. Every other service's unit `Requires=` the migrator's. The migrate, drain and resume pods are written as Pods that never restart, not Jobs: `kube play` runs a Job only from podman 5, and a Pod from 4.9 (Ubuntu 24.04's podman) on. |
| `hostUsers: false` | `UserNS=nomap` on every unit, as compose: rootless podman cannot map a range per pod. |
| The app as its container's first process | Every Trax container runs under podman's init (`io.podman.annotations.init/<container>: "true"`, on a Deployment's own metadata, where `kube play` reads it). As the first process of its PID namespace the .NET host cannot abort: the kernel drops the SIGABRT an unhandled exception ends in, and the container exits 139, as a segfault would. Under the init it exits 134, and a stop's SIGTERM is passed on, so a stopped service exits 0. On podman 4.9 a unit's stop kills its pod's containers (137) without their grace period, whatever the YAML says; podman 6.2 stops them with SIGTERM. |
| Network policies | None: `kube play` does not read them. The network holds only this app's pods, and is written isolated: with netavark 1.7 or later (podman 5 and 6, measured on podman 5.7 with netavark 1.16 and podman 6.2 with netavark 2.1) `isolate=strict`, so no container on another network reaches its pods, and the hub's published port and the pods' way out still work. Netavark before 1.7 (podman 4.9 on Ubuntu 24.04 has 1.4) refuses `strict`, so there the deploy writes `isolate=true`, which keeps out only other networks that set it, as other Trax stacks do: a container on podman's default network, `podman-default-kube-network` or a compose stack's network still reaches the app's Postgres and RabbitMQ. A `try` environment deploys and says so; a `production` one refuses, before anything is built, unless its `acceptUnenforced` names `network-isolation`. `trax deploy` and `plan` ask this host's podman which it has. Podman applies the option only when it creates the network, so when the network file changed (a stack deployed before isolation was written, or netavark upgraded past 1.7) the install lines stop every unit, run `podman network rm -f <app>-<env>` and restart the network's unit with the rest, after the drain. A tailnet exposure's edge listens on a Unix socket only its own pod mounts. |
| The operator's Ingress and the edge's own pod | Tailscale and the edge in a pod of their own beside the hub's. |
| The egress as a native sidecar, and an admission policy | `kube play` waits for every init container to exit, so a native sidecar would hold the pod from starting (podman 6.2). The sidecar is an ordinary container that runs `run`: it listens, puts the rules back, then gives up root and every capability and serves. The `egress-rules` init container stays, with `io.podman.annotations.init.container.type: always` so it runs on every start of the pod, and runs `hold`, since the app starts beside the sidecar rather than after it (see [egress](#egress)). `podman pod restart` makes the pod's network namespace afresh without running init containers, and the sidecar putting the rules back is what holds it then; restart the unit instead, which plays the pod again. No admission policy: podman reads none. After the migration, the migrate pod's sidecar is stopped, and the drain and resume pods' once each has run. |
| A held hub with a tailnet exposure | The hub's pod has the egress and its rules; Tailscale and the edge are in their own pod, which the rules do not reach, so Tailscale reaches its control plane and relays as it would anywhere. A Tailscale state volume an earlier deploy wrote as another user has to be removed (or given to uid 65533). |

`plan --env home` writes the same files without building an image or writing the secret file. `status`, `logs`
and `destroy` do not reach a podman environment and say what does: `systemctl --user status`, `journalctl --user -u
<app>-<env>-<service>`, and stopping the units and deleting them from `~/.config/containers/systemd/`
(`podman volume rm <app>-<env>-data` then deletes the database).

## SDK Reference

> [ExportIr](/docs/sdk-reference/statemachine-api/machine#exporting-the-ir) | [IR format](/docs/sdk-reference/statemachine-api/ir-format) | [DeployManifest](/docs/sdk-reference/configuration/deploy-manifest) | [TraxMigrate](/docs/sdk-reference/configuration/trax-migrate)
