# Decisions

Why a thing in `Trax.Cli` is the way it is, which alternatives were weighed, and what each
cost. A documentation page tells you what the rule *is*; an ADR tells you whether it is a
deliberate constraint or an accident, so you can tell which ones are safe to change.

Read the relevant one before proposing to change a rule. If your work contradicts one, say
so rather than silently overriding it.

## Scope

**These bind `Trax.Cli` only.** A decision binding more than one Trax repo lives in the
central corpus, at `Trax.Docs/adr/`, and declares which repos must obey it. These omit that
key, because the path already says it.

Numbering is per directory, so `0001` exists in several folders. Cite one of these as
`cli/0001`.

## How they are checked

The `adr-guard` job in `.github/workflows/ci.yml`, at the repository root, runs the guard against
this directory on every pull request that touches this folder or a folder upstream of it. The
guard is built from `Trax.Docs/tools/Trax.Adr.Guard` in the same checkout. To run the same check
locally, from this folder, pass the flags the job passes (`.github/ci/packages.json`), or the
census is not checked at all:

```bash
dotnet run --project ../Trax.Docs/tools/Trax.Adr.Guard -- \
  --repo . \
  --known-areas tooling,platform,testing \
  --census-root tests/Trax.Cli.Tests.Meta
```

The format is `.claude/skills/recording-decisions/ADR-FORMAT.md`.

## By area

| Area | ADRs |
| --- | --- |
| `platform` | [0001](./0001-the-machine-toolchain-is-half-in-process.md), [0006](./0006-a-podman-environment-is-written-as-quadlet-units-not-run.md), [0007](./0007-hubs-roll-with-overlap-after-a-drain.md), [0008](./0008-deploy-hardening-never-stops-a-running-app.md) |
| `tooling` | [0001](./0001-the-machine-toolchain-is-half-in-process.md), [0002](./0002-generated-code-refuses-a-schema-name-it-cannot-emit.md), [0004](./0004-generate-force-replaces-only-on-success.md), [0005](./0005-a-machine-id-is-kebab-case.md), [0006](./0006-a-podman-environment-is-written-as-quadlet-units-not-run.md) |

## All of them

| # | Decision | Areas |
| --- | --- | --- |
| [0001](./0001-the-machine-toolchain-is-half-in-process.md) | The machine toolchain runs C# in process and TypeScript by shelling to node | tooling, platform |
| [0002](./0002-generated-code-refuses-a-schema-name-it-cannot-emit.md) | Generated code refuses a schema name it cannot emit, rather than rewriting it | tooling |
| [0004](./0004-generate-force-replaces-only-on-success.md) | `generate --force` replaces its output only on success, and never a repository | tooling |
| [0005](./0005-a-machine-id-is-kebab-case.md) | A machine id is kebab-case, and `trax machine` refuses any other | tooling |
| [0006](./0006-a-podman-environment-is-written-as-quadlet-units-not-run.md) | A podman environment is written as Quadlet units, not run, with its secrets from `.env` outside the project | tooling, platform |
| [0007](./0007-hubs-roll-with-overlap-after-a-drain.md) | A deploy drains the hosts before it rolls them, and then a hub's next copy starts beside the old one | platform |
| [0008](./0008-deploy-hardening-never-stops-a-running-app.md) | Deploy hardening that could stop a running app is opt-in, and production's security logs outlive it | platform |
