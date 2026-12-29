# Trax

One repository, one folder per package family. This file covers what spans folders: the layout,
how they depend on each other, how to build, test and release. **Read the `AGENTS.md` in the
folder you are working in** as well; it routes to that folder's decisions and names the guards
that enforce them.

## Where the rules live

| You want | Look in |
|---|---|
| Why a rule exists, and what it cost | `<Folder>/docs/adr/`, indexed in that folder's `docs/adr/README.md` |
| Why a rule that spans folders exists | `Trax.Docs/adr/`, indexed by folder in `Trax.Docs/adr/README.md` |
| What the rule *is* | the published docs under [traxsharp.net/docs](https://traxsharp.net/docs) (source in `Trax.Docs/`) |
| How to record a new decision | `.claude/skills/recording-decisions/` |

Published rule pages, all under [traxsharp.net/docs](https://traxsharp.net/docs):

| Topic | Page |
|---|---|
| Where each kind of thing lives | `/docs/contributing/repository-layout` |
| Builder pattern and state markers | `/docs/contributing/api-conventions#builder-pattern` |
| `Add*` vs `Use*` extension naming | `/docs/contributing/api-conventions#extension-method-naming` |
| Test folder layout, fixtures, determinism, coverage | `/docs/contributing/test-conventions` |
| Writing a migration, provider dialects | `/docs/contributing/writing-migrations` |
| Registration order, and what fails when it is wrong | `/docs/reference/registration-order` |
| Reading the service collection in a registration extension | `/docs/contributing/api-conventions#reading-the-service-collection` |
| The shipped architecture-guard packages | `/docs/reference/architecture-guards` |
| Docs conventions, voice, link format | `/docs/contributing/writing-docs` |
| Debugging across processes with `trax.log` | `/docs/effect/debug-across-processes-with-the-log-table` |

**A code change and its docs change land in the same pull request.** If you change a public API,
the page under `Trax.Docs/sdk-reference/` changes with it, and a new migration gets its section in
`Trax.Docs/reference/schema-migrations.md`. `PublicApiIsDocumentedTests` and
`MigrationsAreDocumentedTests` in `Trax.Docs` fail the build when either is missing. A change to
what an app's code looks like (a new API, a lexicon line, a test helper, a CLI command) also
updates the agent skill that teaches it, under `Trax.Docs/skills/`: the router in
`Trax.Docs/skills/trax/SKILL.md` ("Which skill next") says which skill owns which area. No test
notices a skill that still teaches the old way. A host's startup checks run without serving with
`dotnet run -- --trax-check`. The site is published from releases, not from
`main` (`Trax.Docs/adr/0043`).

## Layout

```
Trax.Core/              Core utilities, the chain, the guard engines (Trax.Core.Testing)
Trax.Effect/            Effect system, data providers, the tables the state machines are stored in
Trax.StateMachine/      The state machines, by language, each an engine and a client: dotnet/
                        (Trax.StateMachine*), ts/ (@traxsharp/state-machine), rust/ (the core
                        the bindings build on), and the conformance/ kits all of them are held to
Trax.Mediator/          Mediator pattern, train bus, train authorization
Trax.Scheduler/         Job scheduling, manifests, remote runners
Trax.Api/               GraphQL API layer, and the React operations console it ships (Trax.Docs/adr/0055)
Trax.Cli/               The `trax` tool
Trax.Samples/           Sample applications and the dotnet new templates
Trax.Docs/              Documentation content, the central ADRs, the ADR guard
Trax.Website/           Next.js site for traxsharp.net
Trax.Egress/            The egress image trax deploy puts beside a service (Go, a Dockerfile; Trax.Docs/adr/0064)
.github/                CI, release, Dependabot; per-folder CI settings in .github/ci/packages.json
```

Each .NET folder has its own `.slnx`, `Directory.Build.props`, `docs/adr/` and `AGENTS.md`. A
folder that holds more than .NET (Trax.StateMachine) keeps its .NET build in `dotnet/`, which is
laid out like any other .NET folder (`.slnx`, `Directory.Build.props`, `.config/`, `src/`,
`tests/` with its `Tests.Meta`), and its `docs/adr/` and `AGENTS.md` at the folder's root, since
they bind every language in it. The root holds `global.json`, `nuget.config` (nuget.org only) and
`Directory.Packages.props`.

## Dependencies

Each folder may reference only the folders before it. Trax.Cli and Trax.Api are both downstream of
Trax.Scheduler and neither may reference the other:

```
Trax.Core → Trax.Effect → Trax.StateMachine → Trax.Mediator → Trax.Scheduler ─┬─→ Trax.Api ─┐
                                                                              └─→ Trax.Cli ─┴─→ Trax.Samples
```

A Trax package is always a `ProjectReference` to its csproj, never a `PackageReference`, so every
build compiles against the same commit (`Trax.Docs/adr/0042`). `DependencyDirectionTests` and
`TraxReferencesAreProjectReferencesTests` in each folder's `Tests.Meta` enforce both. The only
Trax `PackageReference`s are in `Trax.Samples/templates/content/`, which is scaffolded outside the
repository, and `Trax.Samples/book/Shopfront/`, the book's project as a reader writes it; in the
repository a `Directory.Build.targets` swaps them for project references.

Third-party versions are pinned once, in the root `Directory.Packages.props`, under Central
Package Management with transitive pinning; a `PackageReference` carries no `Version`.

## Layers

Trax's layers are concepts, not folders: `Trax.Effect` alone holds data, plumbing and
`ServiceTrain`, and the tables of the machines whose code is in `Trax.StateMachine`. Anything written about a change (a PR description, a plan, a work item,
a release note) marks the layers it touches with these squares, inner to outer, several when it
crosses layers. The square always sits next to words or an id; colour never carries the meaning
alone.

A one-liner (a list item, a release note) starts with its squares. Anything with a body is a
callout, the way GitHub draws its alerts: a `>` quote whose first line is the squares and a bold
title, the body below it. A security change or an open hotspot uses GitHub's `> [!CAUTION]`.

| | Layer (scope) | What's in it |
|---|---|---|
| 🟨 | Data (`data`) | `Trax.Effect.Data.*` (Postgres, Sqlite, InMemory), migrations, SQL, the run-record tables |
| 🟫 | Plumbing (`plumbing`) | Effect providers, junction providers, broadcasters (RabbitMQ, SignalR), lifecycle hooks |
| 🟩 | Trains (`trains`) | `Train` (Core), `ServiceTrain` (Effect), junctions, chains, Memory, decisions, `Parallel` |
| 🟪 | Machines (`machines`) | `Trax.StateMachine/`: the engines in C# (`Trax.StateMachine*`, `IrMachine` among them), TypeScript (`@traxsharp/state-machine`) and Rust, their clients (`Trax.StateMachine.Client`, the TypeScript client, `trax-state-machine-client`), and the conformance kits that hold the three engines and the three clients to the same answers |
| 🟧 | Dispatch (`dispatch`) | Mediator (train bus, authorization), Scheduler (jobs, manifests, recovery), remote runners, Lambda |
| 🟦 | Surface (`surface`) | Api (GraphQL, auth, persisted operations, generated clients, the React operations console) |
| ⬛ | Tooling (`tooling`) | CLI, analyzers, architecture and ADR guards, CI, release, docs |
| 🟥 | Security (`security`) | Not a layer: a flag on anything that changes authentication, authorization or exposure |

Trains are the layer everything outside them speaks: Dispatch runs them, Surface exposes them,
Machines invoke them, Data records their runs. A scheduling fix is 🟧, not 🟩; a change to what a
train does is 🟩. Machines are purple rather than red because red and green are the pair most
often confused, and machines and trains appear together constantly.

### Flow roles

Squares say where a change sits in the code. A second axis says what a thing *does* in a flow,
using event storming's sticky-note colours as circles, so the shape tells the two apart. Use the
circles when describing or diagramming a flow (a machine's design, a feature's sequence), and the
squares when describing a change.

| | Role | In Trax |
|---|---|---|
| 🔵 | Command: an actor asks for something | A GraphQL mutation, a train's input, a trigger sent to a machine |
| 🟠 | Event: something happened (past tense) | A machine transition, a lifecycle or junction event, a broadcast |
| 🟣 | Policy: whenever this, then that | Machine rules and guards, timers, a decider |
| 🟡 | Aggregate: the thing whose state the flow changes | A machine instance and its snapshot |
| 🟢 | Model/View: the shape of what is read | A GraphQL query's result, a dashboard view (schemas, not tables) |
| 🟤 | Actor: who issues the command | A user, an operator, the host itself (`Actor`) |
| 💟 | External system | An invoked train on a remote runner, an identity provider, a consumer's service |
| 🔴 | Hotspot: a problem or open question | Usually attached to a policy; often a 🟥 change once it is fixed |

**What Trax calls a machine "event" is a 🔵 command** in these terms: a request that the machine
may refuse. The transition it causes is the 🟠 event. Name them that way in an event-storming
session, or the two vocabularies will cross.

## Building and testing

From a folder (from `Trax.StateMachine/dotnet` for the C# state machines):

```bash
dotnet build          # must be zero warnings (CI builds with -warnaserror)
dotnet csharpier format .
dotnet test
```

Each folder's `.config/dotnet-tools.json` pins CSharpier; run `dotnet tool restore` first so the
formatter is that version.

Postgres-backed suites read their port from `TRAX_TEST_PG_PORT` and fall back to 5432. The compose
files (`Trax.Samples/docker-compose.yml` has Postgres and RabbitMQ) take `TRAX_PG_PORT` for the host
side of the mapping. Several projects may share one Docker daemon: start only what you need, and do
not stop or recreate containers you did not start.

Do not suppress warnings with `#pragma` or `<NoWarn>`; the analyzer profile below refuses both.
Fix the cause: give the member a real value, make it `required`, or make the type nullable.

### The analyzer profile

Every .NET folder, sample, template and the book's Shopfront builds under the Trax.Analyzers
profile (`Trax.Docs/adr/0061`): each folder's `Directory.Build.props` imports
`Trax.Analyzers/Trax.Analyzers.InRepo.props`, which builds the rules from source and applies the
profile in `Trax.Analyzers/rules.txt`. Every rule listed there as `error` fails the build, in `src`
and tests alike. Those are the rules Meziantou.Analyzer (which `Trax.Analyzers` copies, renamed
`MA0004` to `TRX0004`) reports by default, plus the ones `rules.txt` marks `added by Trax`, such as
TRX0045 (no blocking I/O, even where the caller must become async).

On top of the rules come the bans in `Trax.Analyzers/src/Trax.Analyzers.Package/bans/`: reading
the clock (`DateTime.Now`/`UtcNow`/`Today`, `Stopwatch`, `Environment.TickCount`), chance
(`Random.Shared`, an unseeded `new Random()`), `System.Console`, `Environment.Exit`/`FailFast`, and
the null-forgiving operator (`x!`, and `null!`/`default!` as TRX0191).

- **The clock** comes from an injected `TimeProvider`: code that reads it can be handed one, and
  tests pass a fixed or fake one. `TimeProvider.System` is only the default when none is passed: a
  DI registration, a `?? TimeProvider.System` fallback, an overload that passes it to one taking a
  clock, or a field default in a type that also takes a clock. `ClockIsInjectableTests` in
  Trax.Core.Tests.Meta refuses a type that reads `TimeProvider.System` and takes no clock, apart
  from the two it lists with their reasons.
- **Null-forgiving**: give the member a real value or make it `required`, test for null, or call
  `NotNull()` (from `Trax.Core.Extensions`) where the assumption must fail loudly. Never call
  `NotNull()` inside an EF query lambda; write the null test there. A test that passes null on
  purpose writes `Null.Of<T>()`.
- **Turning a rule off** happens in two places only. A rule off for the whole repository is a line
  in the root `.globalconfig`, with `# Exempt:` (keeping it would break a published promise) or
  `# Deferred:` (owed work) and the reason above it. A folder turns off a ban group
  (`TraxBanConsole=false` and the like) in its own `Directory.Build.props`, with the reason in a
  comment; only Trax.Cli does, for the console. `AnalyzerProfileTests` in Trax.Core.Tests.Meta
  refuses everything else: `#pragma warning disable`, `[SuppressMessage]`, `NoWarn` or
  `WarningsNotAsErrors` naming a rule, `RunAnalyzers=false`, `ImportDirectoryBuildProps=false`,
  `GlobalAnalyzerConfigFiles` or `EditorConfigFiles` items, `Analyzer` or `AdditionalFiles`
  removed, nearer `.editorconfig`, `.globalconfig` or ban files, a nearer `Directory.Build.props`
  that cuts a project off the profile, and a file marked or named as generated outside the places
  a generator writes.
- **One type per file** (TRX0048). When you split a file, add the new file to the `source:` list of
  any SDK reference page that named the old one.

The automatic fixes help with the bulk (`dotnet format analyzers <sln> --diagnostics TRX0004
--severity error`), but read the result: `ExplicitCapture` on a regex read by group index, a
comparer added to a dictionary that is hashed or serialized, or a culture change in text that
feeds a digest changes behaviour.

### Lockfiles

Every project commits a `packages.lock.json`, and CI restores with `--locked-mode`. A modified
lockfile you did not mean to change is a mistake; regenerate deliberately after a real dependency
change with `dotnet restore <Folder>/<Folder>.slnx --use-lock-file --force-evaluate`
(`Trax.StateMachine/dotnet/Trax.StateMachine.slnx` for the machines), for every folder whose graph moved (a root `Directory.Packages.props` change can move all of them).

**A test downloads nothing while it runs that no lockfile pins.** The runner `trax-test` uses gives
the test step no network at all, and the step before it fetches only the packages the checkout's
lockfiles name. So a test that needs packages restores them from what the repository's restore
already downloaded (the scaffold tests' `nuget.config` points at the global packages folder), or
copies an npm folder with a committed `package-lock.json` that its row in
`.github/ci/packages.json` lists under `npm`, which CI and `trax-test` install before the build.
A test that installs a package by name at run time passes on CI's open network and fails there.

A version you bump by hand is at least 7 days old, the same cooldown Dependabot keeps
(`.github/dependabot.yml`), so a hijacked release is usually caught and pulled before it lands.
Security fixes are the exception. The same goes for a new upstream tag of the analyzers
(`Trax.Analyzers/AGENTS.md`).

### A new runtime version forces itself on you

`Trax.Effect` is built against specific `Microsoft.Extensions.*` patch versions, which become the
floor for everything above it. A restore that violates it fails with `NU1109`/`NU1605` naming the
exact packages. **Bump only those.** Do not blanket-bump the whole `10.0.x` line: it sweeps in
`Microsoft.AspNetCore.Authentication.JwtBearer`, which drags `Microsoft.IdentityModel.*` across
many minor versions, changes `ConfigurationManager` JWKS-refresh throttling, and breaks Trax.Api's
Cognito key-rotation tests (401 instead of 200).

## CI

`.github/workflows/ci.yml` runs on every pull request. Its first job decides which folders the
change can affect: a folder runs when it or anything upstream of it changed, and a change outside
every folder runs everything. Each .NET folder then gets the same steps (locked restore, lock and
deprecation checks, build, pack with package validation, tests, the ADR guard), with the services
and databases its entry in `.github/ci/packages.json` names. A slow test project can be carved
out of its folder's job into one of its own, beside it: a `suites` entry there names it, the
folders it runs for and its paths, and the folder's row leaves its tests out with a `--filter`
(the console's browser tests, `console-browser`, are one). Trax.StateMachine has no folder job:
its C# solution, its TypeScript engine, its Rust engine and the checks that span them are four
suites (`state-machine-dotnet`, `state-machine-ts`, `state-machine-rust`,
`state-machine-conformance`), each with its own paths. The three language suites run only for
their own language and `conformance/` (the Rust one also for the TypeScript engine its fuzz runs),
but `state-machine-conformance` runs for anything in the folder, and the change detector selects
the folder and everything downstream of it for any change there, so even a `rust/`-only change
runs the C# conformance tests and the Mediator, Scheduler, Api, Cli, Samples and Docs jobs. None of them reruns Trax.Effect. **`CI result` is the one required check.**

## Releases

**The commit type controls what a release contains; you control when it happens.** `feat:` cuts a
minor, `fix:`, `perf:` and `revert:` a patch; the rest (`ci:`, `chore:`, `docs:`, `refactor:`,
`test:`, `style:`) publish nothing. A pull request is squash-merged with its title as the commit,
so the title's type is what counts.

Merging to `main` publishes nothing. To release, dispatch **Release** in the Actions tab. It runs
the full CI over every folder, then semantic-release reads every commit since the last `v*` tag
and cuts **one** version for **every** package, at the highest bump those commits call for:
the NuGet packages, the TypeScript engine, `@traxsharp/state-machine`, on npm, and the egress
image, `ghcr.io/traxsharp/trax-egress`, whose digest is packed into Trax.Cli. Both
the versioning and the publish job wait on the protected `release` environment. After the
packages are on nuget.org, publish the site by dispatching **Website** with the new tag (`v1.63.1`);
the release does not do it.

The release notes list one line per commit, so a squash-merged pull request is one line. To say
more, give the pull request description a `## Release notes` section: what a user of the packages
will notice, with `###` sub-headings if it needs them. The release copies it, under the pull
request's title, above the commit list (`.github/release/pr-release-notes.mjs`). Write one for
every `feat:` pull request of any size; a small fix needs none. It is published as written, so it
names no work-item ids and describes a security fix, never the attack. Only an author with write
access has their section copied. A title whose scope names layers gets their squares, in its
heading and in the commit list.

**Never write `BREAKING CHANGE:` in a commit body or footer** unless explicitly told to: it cuts a
major, which is permanent on nuget.org. Describe breaking changes in the PR description instead.

After a release, set `PackageValidationBaselineVersion` in each folder's `Directory.Build.props`
to the version just released, so package validation compares against it.

## Pull requests

Title: a conventional-commit subject whose scope names the layers it touches (`fix(dispatch):
refuse …`, `feat(data,machines): add …`; see Layers). A scope that is not a layer, such as
`chore(deps):`, is left as written. `.github/workflows/pr-lint.yml` checks the title: a
conventional type, layer scopes inner to outer, no `!` or `BREAKING CHANGE`, and no work-item ids
or co-author trailers. Body: what changed and why, how it was tested, and anything it
must merge after. Commit messages and PR descriptions read as though a developer wrote them for
other developers: direct, specific, no hedging.
