# Trax.Cli

The `trax` command-line tool: scaffolds Trax projects from a GraphQL or OpenAPI schema, and
generates state-machine artifacts (IR, TypeScript twin, differential corpus) from a compiled
machine. It sits after `Trax.Scheduler` in the dependency order, and the declared order puts
`Trax.Samples` downstream of it: `DependencyDirectionTests` lists `Trax.Cli` among Samples'
allowed upstream. No other folder references a `Trax.Cli` project today, so in practice nothing
depends on it yet.

This file is the entry point. It routes; it does not restate the rules.

## Architecture decisions

`docs/adr/` records **why** things are the way they are. A documentation page says what the
rule is; an ADR says whether it is a deliberate constraint or an accident, so you can tell
which ones are safe to change. Read the relevant one before proposing to change a rule, and
if your work contradicts one, say so rather than silently overriding it.

| Working on | Read first |
| --- | --- |
| anything under `Machines/` | [0001](./docs/adr/0001-the-machine-toolchain-is-half-in-process.md), the C# half loads a compiled assembly and the TypeScript half spawns node |

Decisions binding more than one folder live in the central corpus at `Trax.Docs/adr/`, whose
index lists them by folder. Twenty name `cli`, three of them superseded: executable guards, the
dependency direction, the three test conventions, the documentation lints, the public API
baseline, test frameworks staying out of shipped libraries, property tests using CsCheck in test projects only (`0044`), exemplars declared by attribute, Trax
owning its vocabulary, tests owning their timeouts, every `PackageVersion` naming a referenced
package, a chain being a declaration (`0016`), and one repository releasing at one version
(`0042`). The index is at
[`../Trax.Docs/adr/README.md`](../Trax.Docs/adr/README.md).

## When your change makes a decision

Most changes do not. When one does (reversing it would cost something real, a future reader
would ask why it is like this, and there were real alternatives), it takes five steps and
the build enforces four. The root CI's `adr-guard` job checks this folder on every pull
request that changes it or a folder upstream of it.

| | Step | Enforced |
| --- | --- | --- |
| 1 | Notice you made a decision, and write the ADR | no, this is the human step |
| 2 | Tag it `areas`, and add it to `docs/adr/README.md` | yes |
| 3 | Say where it stands in `## Status` and record it in `## Changelog` | yes |
| 4 | Give it `## Exemplars`: guards, `**Enforced elsewhere:**`, or `**Unenforced:**` with a reason | yes |
| 5 | Have each guard you named cite the ADR back, in its docstring and its failure message | yes |

Step 1 is the only one you have to remember, because no test can detect a decision you chose
not to record. The format is
[`.claude/skills/recording-decisions/ADR-FORMAT.md`](./.claude/skills/recording-decisions/ADR-FORMAT.md).

## Guards

`tests/Trax.Cli.Tests.Meta/` holds the shared convention guards every .NET folder runs (the list is `SharedGuardsTests.Shared` in Trax.Core.Tests.Meta), `PublicApiSurfaceTests` (`docs/0010`), and two of this
folder's own. `EgressContractTests` reads the constants the Go egress image and the C# renderer share
(the uid, the loopback ports, the commands, the variables) from both sources and fails on any
difference (`docs/0064`), and holds `DeployEgress.Normalize` to the entry corpus the image's tests read too
(`Trax.Egress/internal/allow/testdata/entries.txt`). `ThirdPartyNoticesTests` regenerates
`src/Trax.Cli/THIRD-PARTY-NOTICES.txt`, which the tool's package carries, from the packages the tool
ships, and fails until the rewritten file is committed. A dependency added, removed or relicensed
fails it; one under a licence with no text in `tests/Trax.Cli.Tests.Meta/Licenses/` fails until
the text is added there.

The census is on: every guard class under that folder is either credited to an ADR or
carries `Not ADR-enforcing:` with a reason, and the `adr-guard` job checks it. A new guard is
unclassified until you choose, and the build says so. Opting out is a normal answer; a reason
that reads as a deferral is not.

## Running the tests

```bash
dotnet test
```

The machine unit tests drive a fake `INodeRunner` and spawn no process at all. The
byte-parity integration test and `MachineGenerateFromPackedToolTests` spawn real node, and they
skip themselves at runtime when node is not on PATH, which is what lets the suite run without
node installed. The second packs this folder's tool, which bundles the engine's generators
into it, so it also skips until `npm ci --ignore-scripts` has run in `Trax.StateMachine/ts`. Its
outside-project tests install the packed engine beside the packages in
`tests/Trax.Cli.Tests/Fixtures/OutsideProject/*`, so they skip until `npm ci --ignore-scripts` has
run in those too; `OutsideProjectPinsTests` keeps their pins equal to the engine's lockfile. Under CI (`CI` set) both fail instead of skipping, since CI installs node and the engine.
`OperationsConformanceTests` spawns node too, to run the C# operations client through
`Trax.StateMachine/conformance/operations/`, and skips or fails the same way; it also fails when the operations
clients committed for that kit are not what `trax client --operations` generates today, so a change to either
emitter regenerates them (the kit's `PROTOCOL.md` has the commands).
`OlloGeneratedFilesTests` fails when the Ollo files `Trax.Samples.ContractSchema.E2E` commits under `Ollo/` are
not what the generators write today: the client under `Client/` and, but for the junctions and each train class's
authorization, the trains, models and `OlloContextContract.cs`. A change to either generator regenerates them, from
`Ollo/`: `trax client --schema ollo-context.graphql --documents 'ops/*.graphql' --name Ollo --namespace
Trax.Samples.ContractSchema.E2E.Ollo.Client --out Client`, and `trax generate --contract --path /ollo/graphql` into a
scratch directory with `--name Trax.Samples.ContractSchema.E2E.Ollo`, copying its files across and formatting them
with CSharpier.
`ManifestCSharpClientTests` fails when the .NET client `Trax.Samples.Recovery.E2E` commits under `Generated/` is not
what `trax client --target dotnet --manifest` writes today; regenerate it from
`Trax.Samples/samples/Recovery/Trax.Samples.Recovery.Client` with the command in that test's doc comment.
Packing (`dotnet pack`, and CI's pack step) needs both, and fails saying so. `NodeRunnerTests` does
spawn a real process, using `dotnet` as a stand-in executable.
