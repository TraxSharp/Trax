# Trax.Samples

Runnable sample applications and project templates, one sample per major Trax feature (ADR
0006). It sits last in the dependency order and references everything.

This file is the entry point. It routes; it does not restate the rules.

## Architecture decisions

`docs/adr/` records **why** things are the way they are. A documentation page says what the
rule is; an ADR says whether it is a deliberate constraint or an accident, so you can tell
which ones are safe to change. Read the relevant one before proposing to change a rule, and
if your work contradicts one, say so rather than silently overriding it.

| Working on | Read first |
| --- | --- |
| a new sample, or an E2E factory's connection string | [0001](./docs/adr/0001-a-sample-e2e-database-must-be-one-ci-provisions.md), a factory CI does not provision reports green while testing nothing |
| a guard fixture, here or upstream | [0002](./docs/adr/0002-the-samples-adopt-the-guards-as-a-consumer-would.md), Bookworm is the only place the fixtures are adopted from outside the folder that ships them |
| a template's `Program.cs` or its console | [0003](./docs/adr/0003-templates-serve-the-dashboard-only-in-development.md), the console and the demo keys exist only in Development |
| a template's package versions | [0004](./docs/adr/0004-the-template-package-carries-its-package-versions.md), versions are generated at pack, Trax's from the release version and the rest from the root pins |
| the README's feature-coverage table, or a new or retired sample | [0006](./docs/adr/0006-one-sample-per-major-feature-proven-end-to-end.md), one sample per major feature, each proven by E2E tests; a feature without a sample is proven upstream and listed in the table |
| `docker-compose.yml` | [0005](./docs/adr/0005-sample-infrastructure-listens-on-loopback-only.md), every published port binds `127.0.0.1` because the credentials sit beside it |

Decisions binding more than one folder live in the central corpus at `Trax.Docs/adr/`, whose
index lists them by folder. Those that name `samples` include executable guards, the
dependency direction, the three test conventions, the canonical train name, the documentation
lints, test frameworks staying out of shipped libraries, property tests using CsCheck in test projects only (`0044`), exemplars declared by attribute, Trax
owning its vocabulary, tests owning their timeouts, every `PackageVersion` naming a referenced
package, a chain being a declaration (`0016`), a demo credential carrying the
`do-not-use-in-production` marker and existing only in Development (`0035`), and one repository releasing at one version (`0042`).
The samples build against the Trax.Mediator in the same commit, whose startup chain check means
every sample train's `Junctions()` must satisfy it for its host to start. The index is at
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

`tests/Trax.Samples.Tests.Meta/` holds the shared convention guards every .NET folder runs (the list is `SharedGuardsTests.Shared` in Trax.Core.Tests.Meta), and
`NoForeignAuthorizationAttributesTests`, which it shares with Trax.Api: no HotChocolate
`[Authorize]` or `[AllowAnonymous]` in a sample (`docs/0013`). The rest are this folder's own.
`E2EDatabaseProvisioningTests` reads the root CI workflow
and `.github/ci/packages.json`, checking every sample factory's *default* connection string
against the ports and databases CI actually creates; a factory that declares none, because its sample runs on SQLite or the
in-memory provider or reads the connection from configuration, gives it nothing to check.
`WorkflowJobFileAccessTests` checks that a workflow job reading a repository file checks the
repository out. `ComposePortsBindLoopbackTests` checks that every port `docker-compose.yml`
publishes is bound to `127.0.0.1`. `DemoKeysCarryTheMarkerTests` checks that every demo
credential a sample registers carries the `do-not-use-in-production` marker.
`RabbitMqCredentialsMatchComposeTests` keeps the samples' RabbitMQ credentials in step with the
user `docker-compose.yml` creates. `FeatureCoverageTableTests` checks the README's feature-coverage
table: every class it names in this folder exists in the file its row links, every feature file it
links is a sample's and declares a `Feature:`, and every E2E project is named by a row, directly or
by a linked feature file it compiles. Rows naming another folder's class are checked for shape only.
`SampleDatabasesAreSeparateTests` keeps every sample on a database of its own that
`docker-compose.yml` creates, since a scheduler fails another sample's manifests in a shared one.
`RabbitMqExchangePerSampleTests` requires every RabbitMQ sample to name an exchange no other sample
uses. `SamplePortsTests` keeps every sample port in 5200-5299 or 5310-5319 and owned by one sample.
`AsyncAssertionsAreAwaitedTests` refuses an async assertion whose Task is dropped unawaited.
`PlaywrightVersionTests` keeps the `Microsoft.Playwright` pin equal to the screenshot script's
Playwright, so the browser tests and the script download one browser build (central ADR `0049`).
`SuitesRunOnceTests` keeps every project CI runs in a job of its own (a suite in
`.github/ci/packages.json`) out of this folder's job, so its tests run once.
`BookPackagePinsTests` checks that the book's shops pin the root's versions, the recorder pins what
Shopfront's tests resolve, and each book fails its restore on an advisory.
`LexiconsAreCheckedTests` requires every `.lexicon` to have a test that checks every file derived
into `machines/`, `access.txt` included: a sample's calls `CommittedMachines.AssertCurrentAsync`
(Trax.StateMachine.Testing), and the book's Shopfront calls it too or reads each file itself.

`tests/Trax.Samples.ApiDashboard.Browser/` drives the operations console in chromium. CI runs it in
its own job, `console-browser`, whenever Trax.Api or anything upstream changes, or the project
does; this folder's job leaves it out. Locally: `trax-test console-browser`. A test there derives from
`Fixtures/ConsoleTest` (whose teardown fails it on a console error, a CSP violation, an off-origin request or
document text sent to a host that requires persisted operations), seeds the state it needs through
`Fixtures/Seed`, signs in as one of `Fixtures/Caller`, and reads the page through the page objects in `Pages/`.
Each test names what it drives with `[Covers("route:/runs/:id")]`, `[Covers("mutation:RequeueDeadLetter")]` or
`[Covers("subscription:OnJunctionEvent")]`; `Tests/ConsoleCoverageTests` fails on a route in `ClientApp/src/AppRoutes.tsx`
or a mutation or subscription the console sends that no test names, and on a name that no longer exists. What no page
can drive goes in its exclusion list, with the reason.

`tests/Trax.Samples.Recovery.Browser/` drives the Recovery page in chromium with Playwright for .NET.
It builds the page with vite, so it needs `npm ci` in the page's folder and in
`Trax.StateMachine/ts`, and chromium installed with the `playwright.ps1` beside its build output.

`samples/StateMachine/web` runs vitest (`npm test`) over its committed twins, after `npm ci` there and in
`Trax.StateMachine/ts`.

`tests/Trax.Samples.ApiDashboard.Browser/` opens the dashboard Trax.Api.Dashboard serves in
chromium, against a host it builds in-process on the in-memory provider, and fails on any
Content-Security-Policy violation. It is here, not in Trax.Api, because browser tests live in this
folder (central ADR `0049`). It needs `npm ci` in `Trax.Api/src/Trax.Api.Dashboard/ClientApp`
before the build, which embeds the app, and the same chromium.

This folder has no `PublicApiSurfaceTests`, which is right: the samples are applications, and
the one package it does ship, `Trax.Samples.Templates`, is template content with no API
surface. The samples reference Trax as projects, which `TraxReferencesAreProjectReferencesTests`
checks. The template content under `templates/content/` and the book's project under `book/` are
the two places with Trax `PackageReference`s: a `Directory.Build.targets` swaps them for project
references inside the repository, and the pack stamps the release version into the template.

`book/Shopfront/` is the project [the Trax book](https://traxsharp.net/docs/book) builds, every
file as its last page leaves it. `BookSampleIsTheBookTests` in Trax.Docs holds it to the pages, so
change a page and this folder together. It has a solution of its own, outside `Trax.Samples.slnx`,
because its tests log in to Postgres and RabbitMQ as the book does: CI runs it in the `book-sample`
suite (locally `trax-test book-sample`). The folder's own guards do not scan it, and
`.csharpierignore` leaves it as the book prints it.

`book/ShopfrontPlain/` is the same shop written without Trax, which the book compares against; CI
runs it in the `book-sample-plain` suite. No page prints its tests, so the folder's test-hygiene
guards scan them with `tests/` (`TestRoots` in the Meta project). `book/ShopfrontRecordings/`
records the shop for the website's figures and is run by hand (`trax-test book-recordings`). The
guards leave it out on purpose: it paces the shop with timed waits so a recording plays at reading
speed, and it asserts with NUnit's `Assert.That`.

The `Bookworm*Guards.cs` files in `tests/Trax.Samples.Tests.Reflection/` are the consumer adoption
path for the shipped guard packages, and have no test bodies by design.

`tests/Trax.Samples.Tests.Chains/` holds a golden of every sample train's declared graph
(`ChainGraph`), one `UnitTests/Goldens/<TrainName>.chain.json` per train. A change to a train's
chain fails it and writes `<TrainName>.chain.json.received` beside the golden; review it and
rename it over the golden. A new sample project with a train needs a reference there, and the
test says so.

The census is on `tests/Trax.Samples.Tests.Meta/`, the folder the `adr-guard` job passes as
`--census-root`: every class there whose name ends in `Tests` is either credited to an ADR or
carries `Not ADR-enforcing:` with a reason. A new guard is unclassified until you choose, and
the build says so. Opting out is a normal answer; a reason that reads as a deferral is not.

It reaches nothing in `Trax.Samples.Tests.Reflection`, and the names there end in `Guards`
rather than `Tests`, so `BookwormDataLayerGuards` and its two siblings would be invisible to
it even if it did. Their citation of `docs/adr/0002` is voluntary; keep it that way.

## Running the samples and tests

```bash
docker compose up -d          # Postgres for the samples and the E2E suites
dotnet test
```
