---
authors: [Theauxm]
repos: [core, effect, statemachine, mediator, scheduler, dashboard, api, cli, samples]
areas: [testing, platform]
status: accepted
---

# Architectural rules are executable guards, not prose

Trax is ten independent repositories with no shared build and no shared checkout. A
convention that lives only in prose cannot be enforced across that boundary, and this
workspace has already proved the point: every rule the project relies on sat in a single
`CLAUDE.md` at the workspace root, which is not a git repo, so nothing versioned it and no
CI could read it.

A rule that matters therefore gets a test that fails when it is broken, and that test ships
in the repo the rule governs.

## Status

**Accepted.** Recorded after the fact. The `Tests.Meta` projects and the `*.Testing`
packages predate this ADR; what is written down here is the principle they already follow,
so the rest of the corpus has something to hang off.

## Considered options

**Prose plus review.** What the project did until now. It fails in the specific way this
workspace makes worse: a reviewer who has not read the workspace `CLAUDE.md` has no way to
know the rule exists, and a contributor who clones one repo never sees it at all.

**A single guard repo checking all the others.** Rejected because it needs every repo
cloned to say anything, which makes the check unavailable locally and couples eight CI jobs
to one repository's availability.

## Consequences

**A guard is a census, not a detector.** Prefer enumerating every instance and forcing each
to be classified over looking for the mistakes somebody thought of in advance.
`NoSilentRegistrationOrderDependenceTests` is the model: it lists every service-collection
introspection site with a justification, and raising the count to silence it is itself the
violation.

**A guard that cannot fail is worse than no guard**, because it reads as coverage while
enforcing nothing. The ADR guard therefore reports how many items each check inspected and
treats zero as a failure unless the check declares that having nothing to check is
legitimate (`Trax.Adr.Guard.GuardResult.Passed`). **The shipped `Trax.Core.Testing`
`GuardResult` does not do this**: its `Passed` ignores `Inspected`, and no guard in any
`Tests.Meta` project reads the count. Carrying that idea into the shipped packages is
outstanding work, not a described state.

**Rules that span repos are duplicated, not shared.** Each .NET folder's `Tests.Meta` carries
its own copy of the shared convention guards; the `Shared` list in Trax.Core's
`SharedGuardsTests` names them. The copies are near-identical rather than identical: each carries its own namespace,
and some have diverged further (Trax.Samples adds `KnownExceptions_AreNotStale` to its
`NoIgnoreAttributeTests`). That is the accepted cost of each repo checking itself alone.
Where a shared guard's check ships in `Trax.Core.Testing`'s `HygieneGuards` (the `[Ignore]`,
legacy-assert, skip-under-CI and assert-after-start rules), every copy calls it instead of
keeping its own patterns, so a pattern added there reaches every folder at once.

**A shared copy must cite a path that resolves in every repo holding it.** A citation of
`docs/adr/0003-x.md` would have to exist eight times over; one of `Trax.Docs/adr/0003-x.md`
is the same string everywhere, which is why every shared guard uses that form. Repo-specific
guards cite their own repo's path instead.

## Exemplars

- `GuardRunnerTests` is this ADR applied to itself: it asserts every check reports what it
  inspected, so a checker whose scan silently stopped matching fails instead of passing.
- [Architecture Guards](/docs/reference/architecture-guards) documents the shipped
  `*.Testing` packages and how a consumer adopts them.

**Enforced elsewhere:** `SharedGuardsTests` in Trax.Core's Tests.Meta project keeps the guards
themselves covered: every .NET folder CI builds has a `Tests.Meta` with the shared guards or an
exemption with its reason, every `Trax.*` folder has a CI entry, and each folder's `AGENTS.md`
names its own guards, names only guards that exist, and counts none of them, and each copy of a
hygiene guard calls the shipped checker. Beside it, each repo's `Tests.Meta` project, plus `HygieneGuards` and
`RepoConventionGuards` shipped from `Trax.Core.Testing`. Those live in the repos they
govern, which this corpus cannot see, so they are recorded here rather than verified here.

Not covered: nothing checks that a rule which *should* have a guard has one. That is the
human step, and no test can detect a decision somebody chose not to record.

## Changelog

- **2026-12-28**: The copies of the hygiene guards call `HygieneGuards`; Trax.Core's and
  Trax.Docs' kept their own regexes until now.

- **2026-12-08**: Replaced the guard counts with `SharedGuardsTests`, which checks the shared
  set is in every .NET folder and that the prose about guards names real ones.
- **2026-09-14**: Recounted the duplicated guard files after `NoTestFrameworkInSrcTests` was
  added to all eight repos.
- **2026-09-11**: Recorded.
