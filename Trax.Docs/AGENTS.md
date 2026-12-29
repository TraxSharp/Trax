# Trax.Docs

The pages published at [traxsharp.net/docs](https://traxsharp.net/docs), the central ADR corpus
(`adr/`, the decisions that bind more than one folder), the agent skills (`skills/`), and the
tools that check them (`tools/Trax.Adr.Guard`, `tools/Trax.Skills.Publish`). It sits downstream of
every .NET folder: its tests compile the pages' code against the Trax projects of the same
checkout and read their public API baselines, so a public change anywhere can fail here.

This file is the entry point. It routes; it does not restate the rules.
[`contributing/writing-docs.md`](./contributing/writing-docs.md) is the rule book for a page: the
voice, the link format, the fence markers, the front matter.

## Architecture decisions

`adr/` is the central corpus, indexed by folder in [`adr/README.md`](./adr/README.md). Every
folder's `AGENTS.md` routes to the central decisions that bind it. The ones about this folder
itself:

| Working on | Read first |
| --- | --- |
| an `adr/` file, or the ADR guard | [0001](./adr/0001-architectural-rules-are-executable-guards.md), a rule is a guard, and the guard cites its ADR back |
| a page that changes with code | [0043](./adr/0043-the-site-is-published-from-a-release.md), the site is published from a release, so a page describes released code |
| a skill under `skills/` | [0056](./adr/0056-agent-skills-are-written-in-the-docs-and-published-from-a-release.md), skills are written here and published from a release |

## When your change makes a decision

Most changes do not. When one does (reversing it would cost something real, a future reader
would ask why it is like this, and there were real alternatives), write the ADR in `adr/` and
add its row to `adr/README.md`. The root CI's `adr-guard` job checks the corpus on every pull
request that changes it: frontmatter (`repos:` is required here), the index, `## Status`,
`## Changelog`, and `## Exemplars` naming guards that cite the ADR back. The format is
[`.claude/skills/recording-decisions/ADR-FORMAT.md`](../.claude/skills/recording-decisions/ADR-FORMAT.md).

## Docs change with code

A public API change updates its page under `sdk-reference/`, a new migration gets its section in
`reference/schema-migrations.md`, and a change to what an app's agent is told to write updates the
skill that owns that area (`skills/trax/SKILL.md`, "Which skill next", says which one). All of it
lands in the pull request that changes the code.

## Guards

`tests/Trax.Docs.Tests.Meta/` holds only the shared convention guards. The folder's own guards are
in `tests/Trax.Docs.Tests` (the pages) and `tests/Trax.Docs.Snippets.Tests` (the code on them):

- Pages and links: `InternalLinksResolveTests`, `RedirectsTests`, `ImagesResolveTests`,
  `CodeLinksToDocsResolveTests`, `SourcePathsExistTests`, `SourceLinksBackTests`,
  `FrontMatterTests`, `PageDescriptionTests`, `NoEmDashesTests`, `NoJekyllSyntaxTests`.
- What the pages must name: `PublicApiIsDocumentedTests`, `MigrationsAreDocumentedTests`,
  `ErrorCodesAreDocumentedTests`, `StartupRefusalsAreDocumentedTests`,
  `TypeScriptExportsAreDocumentedTests`, `PackagesPageTests`, `NpmPackageNameTests`.
- SDK reference pages: `SdkReferenceFrontMatterTests`, `SdkReferenceSignatureTests`,
  `SdkReferenceBlockTests`.
- Facts a page states: `ApiDashboardPageTests`, `StateMachinePagesTests`.
- Skills: `SkillsAreWellFormedTests`, `SkillsCoverMigrationGuidesTests`, `SkillsMatchTheShippedSurfaceTests` (every `trax` command and option a skill names ships, and every command and lexicon keyword is named in one).
- CI: `DocsRunOnEveryFolderTheyReadTests`, the docs tests run whenever a folder they read changes.
- Code on the pages: `EveryCSharpFenceIsMarkedTests`, `CompiledSnippetsTests`, `FollowedPagesTests`,
  `SampleExcerptsMatchSourceTests`, `ExcerptsTests`, `SnippetCompilerTests`,
  `DocsPackageVersionsTests`, `BookSampleIsTheBookTests`, `QuickStartHostTests`,
  `QuickStartScenariosTests`, `TestExcerptsNameTheirPagesTests`.

`tests/Trax.Adr.Guard.Tests` and `tests/Trax.Skills.Publish.Tests` test the two tools.

## Running the tests

```bash
dotnet test
```
