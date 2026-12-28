# Decisions

Why a thing in `Trax.Analyzers` is the way it is, which alternatives were weighed, and what each
cost. A documentation page tells you what the rule *is*; an ADR tells you whether it is a
deliberate constraint or an accident, so you can tell which ones are safe to change.

## Scope

**These bind `Trax.Analyzers` only.** The decision to keep a copy of Meziantou.Analyzer rather
than reference it, and to put the Trax repository under the profile, is central:
`Trax.Docs/adr/0061`.

Numbering is per directory. Cite one of these as `analyzers/0001`.

## How they are checked

Nothing checks this directory yet: the `adr-guard` job fails a corpus it finds empty, so this
folder's row in `.github/ci/packages.json` has no `adr` entry. The pull request that adds the first
ADR adds that entry too; `SharedGuardsTests` in Trax.Core fails until it does. The format is `.claude/skills/recording-decisions/ADR-FORMAT.md`.

## All of them

None yet.
