# Trax.Core

The foundation: trains, junctions, railway error propagation, the memory dictionary, the
deprecated Roslyn analyzer, and the `Trax.Core.Testing` guard engines. It depends on no other folder,
and the other seven code folders all depend on it, directly or through
`Trax.Effect`, so a change here reaches every one of them and every consumer. Trax.Docs' snippet
tests compile against it; Trax.Website holds no .NET reference to it.

This file is the entry point. It routes; it does not restate the rules.

## Architecture decisions

`docs/adr/` records **why** things are the way they are. A documentation page says what the
rule is; an ADR says whether it is a deliberate constraint or an accident, so you can tell
which ones are safe to change. Read the relevant one before proposing to change a rule, and
if your work contradicts one, say so rather than silently overriding it.

| Working on | Read first |
| --- | --- |
| the analyzer, or a new diagnostic | [0001](./docs/adr/0001-chain-composition-errors-are-compile-time.md), deprecated: it checks no chain that can be written today |
| `Train.Junctions()`, `DeclaredChain()`, the chain recorder or `ChainVerification` | central `docs/0016`, a chain is a declaration, and the replay has to mirror how the runtime stores and finds values |
| `Train.NewMonad()` or `ChainRecordedException`, or narrowing anything that shipped public | [0002](./docs/adr/0002-a-shipped-seam-stays-public-and-hidden.md), both stay public and hidden because the published Trax.Effect overrides `NewMonad()` |
| `FailureClass`, or how a junction carries a failure's class in `TrainExceptionData` | central `docs/0020`, a failure is classified where it happens and the answer is carried |
| `Parallel`, `Branches`, `BranchesFailedException`, or how `ChainVerification` replays branches | central `docs/0045`, a Parallel step runs a fixed set of branches on copies of Memory, and the join commits |
| `Decide`, `Switch`, `Gate` or `Scale`, `IDecider`, or how `ChainVerification` replays tracks | central `docs/0040`, a chain declares every track and a decider chooses one per run; the tracks are part of the declaration `docs/0016` describes |

Decisions binding more than one folder live in the central corpus at `Trax.Docs/adr/`, whose
index lists them by folder. Those that name `core` include executable guards, the
dependency direction, the three test conventions (AwesomeAssertions, no `[Ignore]`, no fixed
delays), the documentation lints, the public API baseline, test frameworks staying out of shipped
libraries, property tests using CsCheck in test projects only (`0044`), exemplars declared by attribute, Trax owning its vocabulary, tests owning their
timeouts, every `PackageVersion` naming a referenced package, a chain being a declaration
(`0016`), failures being classified where they happen (`0020`), a warning failing the CI build
(`0032`), packages validating against their last release (`0033`), a chain declaring every track a decider
chooses between (`0040`), one repository releasing at one version (`0042`), and the site
publishing from a release (`0043`). The index is at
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
[`.claude/skills/recording-decisions/ADR-FORMAT.md`](../.claude/skills/recording-decisions/ADR-FORMAT.md).

## Guards

`tests/Trax.Core.Tests.Meta/` holds the shared convention guards every .NET folder runs (the list is `SharedGuardsTests.Shared` in Trax.Core.Tests.Meta). The engines behind several of them ship from here in
`Trax.Core.Testing` for consumers to subclass. `PublicApiSurfaceTests` keeps the published surface
in a committed baseline (`docs/0010`). These scan the whole repository, not only this
folder:

- `SharedGuardsTests` checks that every .NET folder CI builds (`.github/ci/packages.json`) has a
  `Tests.Meta` with the shared guards, or an exemption with its reason; that every `Trax.*` folder
  has a CI entry; that each folder's `AGENTS.md` names the guards that are its own (Trax.Docs' in
  `Trax.Docs.Tests` and `Trax.Docs.Snippets.Tests` too), names only guards that exist, and counts
  neither guards nor ADRs; that every relative link in an `AGENTS.md` or an ADR index resolves; and
  that each copy of a hygiene guard calls the checker `HygieneGuards` ships (`docs/0001`).
- `PackageValidationBaselineTests` checks that every folder validates its packages against the same
  release, and that no shipped project turns validation off unless the test lists it as not yet
  released (`docs/0033`).
- `CommittedBinariesTests` checks that the repository holds no `.exe`, `.dll`, `.jar` or other
  binary but the ones it lists, each with the SHA-256 its publisher published (today only the Rider
  plugin's Gradle wrapper JAR).
- `ClockIsInjectableTests` checks that shipped code writes `TimeProvider.System` only as a
  default: a type that reads it also takes a `TimeProvider`, apart from the two members it lists
  with their reasons.
- `DevcontainerTests` checks that the devcontainer mounts the repository root, restores
  `Trax.Effect.slnx`, and runs the exact SDK `global.json` pins.
- `AnalyzerProfileTests` checks that every .NET folder builds under the analyzer profile and turns
  a rule off only where the root `AGENTS.md` says (`docs/0061`).
- `ImagePinsTests` checks that every `FROM` in every `Dockerfile` names its image by digest (k3s
  in `.github/ci/deploy/Dockerfile` is the one exception, with its reason), that every folder
  holding a `Dockerfile` has a Dependabot `docker` entry, and that every Postgres and RabbitMQ in
  a compose file is the one `.github/ci/services/Dockerfile` pins for CI.
- `PackageImplicitUsingsTests` checks that each package's `build/<id>.props` adds as global usings
  only namespaces the package declares and holds extension classes in, that it honours
  `TraxImplicitUsings=false`, that `buildTransitive/<id>.props` imports it, that the csproj packs
  both, and that no namespace is added by two packages.
- `InteractionMatrixTests`: a new `ChainStepKind` member needs a row in
[`docs/interaction-matrix.md`](./docs/interaction-matrix.md) naming the test that covers it with
each existing feature (requeue, cancel, junction events and the rest), and so does each
state-machine feature the test lists in `MachineFeatures`, in the file's machine-features table.

The census is on: every guard class under that folder is either credited to an ADR or
carries `Not ADR-enforcing:` with a reason, and the `adr-guard` job checks it. A new guard is
unclassified until you choose, and the build says so. Opting out is a normal answer; a reason
that reads as a deferral is not.

## Running the tests

```bash
dotnet test
```
