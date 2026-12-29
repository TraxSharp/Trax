using Trax.Core.Extensions;

namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// The guards themselves are covered: every folder CI builds with .NET runs the shared convention
/// guards, every Trax folder is one CI builds, and each folder's <c>AGENTS.md</c> names the
/// guards that are its own and only guards that exist.
///
/// <para>
/// A convention guard checks the folder it lives in, so a folder without a <c>Tests.Meta</c>
/// project is checked by nothing, and nobody notices because no test fails. The prose about
/// guards drifts the same way: a count in an <c>AGENTS.md</c> was right the day it was written
/// and wrong after the next guard landed. This scans the whole repository, not only Trax.Core.
/// </para>
///
/// <para>Enforces <c>Trax.Docs/adr/0001-architectural-rules-are-executable-guards.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0001-architectural-rules-are-executable-guards.md")]
[TestFixture]
public partial class SharedGuardsTests
{
    private const string Adr = "Trax.Docs/adr/0001-architectural-rules-are-executable-guards.md";

    /// <summary>
    /// The guards every .NET folder's <c>Tests.Meta</c> carries a copy of. A rule that binds every
    /// folder goes here when its guard is added to all of them.
    /// </summary>
    internal static readonly string[] Shared =
    [
        "DependencyDirectionTests",
        "DirectoryBuildPropsVersionTests",
        "ExtensionMethodNamingTests",
        "NoFixedTaskDelayTests",
        "NoIgnoreAttributeTests",
        "NoLegacyAssertTests",
        "NoOrphanPackageVersionTests",
        "NoSkipUnderCiTests",
        "NoTestFrameworkInSrcTests",
        "NoUnsynchronisedAssertAfterStartTests",
        "TestFolderLayoutTests",
        "TraxReferencesAreProjectReferencesTests",
    ];

    /// <summary>
    /// .NET folders with no <c>Tests.Meta</c>, each with <c>Exempt:</c> (the shared guards do not
    /// fit it) or <c>Deferred:</c> (owed work) and the reason.
    /// </summary>
    private static readonly Dictionary<string, string> WithoutMetaProject = new(
        StringComparer.Ordinal
    )
    {
        ["Trax.Analyzers"] =
            "Exempt: most of the folder is a copy of Meziantou.Analyzer kept in upstream's style so a "
            + "sync reads as a diff (Trax.Analyzers/AGENTS.md); ProfileTests and the pin projects "
            + "hold the parts that are Trax's own.",
    };

    /// <summary>
    /// Test projects besides <c>Tests.Meta</c> whose classes are the folder's guards, so its
    /// <c>AGENTS.md</c> names them too. Trax.Docs keeps its page and snippet guards there.
    /// </summary>
    private static readonly Dictionary<string, string[]> GuardProjectsOutsideMeta = new(
        StringComparer.Ordinal
    )
    {
        ["Trax.Docs"] = ["tests/Trax.Docs.Tests", "tests/Trax.Docs.Snippets.Tests"],
    };

    /// <summary>The .NET folders CI builds that are expected to carry a <c>Tests.Meta</c>.</summary>
    internal static IEnumerable<string> GuardedFolders() =>
        CiFolders.Dotnet.Where(folder => !WithoutMetaProject.ContainsKey(folder));

    [TestCaseSource(nameof(GuardedFolders))]
    public void EveryDotnetFolder_RunsTheSharedGuards(string folder)
    {
        var tests = Path.Combine(MetaProject(folder), "Tests");

        var missing = Shared
            .Where(name => !File.Exists(Path.Combine(tests, name + ".cs")))
            .ToList();

        Directory
            .Exists(MetaProject(folder))
            .Should()
            .BeTrue(
                $"{folder} is a .NET folder CI builds, so it needs "
                    + $"{Relative(MetaProject(folder))} with the shared guards, or an entry with its "
                    + $"reason in {nameof(SharedGuardsTests)}.{nameof(WithoutMetaProject)}. See {Adr}."
            );

        missing
            .Should()
            .BeEmpty(
                $"every .NET folder runs the shared convention guards; copy the missing ones from "
                    + $"Trax.Core/tests/Trax.Core.Tests.Meta/Tests. See {Adr}. Missing in {folder}:\n  "
                    + string.Join("\n  ", missing)
            );
    }

    /// <summary>
    /// The shared guards whose check ships in <c>Trax.Core.Testing</c>'s <c>HygieneGuards</c>, and
    /// the checker each copy calls. A copy that keeps its own patterns falls behind the next one
    /// added there, so it calls the shipped checker and declares no regex of its own.
    /// </summary>
    internal static readonly Dictionary<string, string> CallsTheShippedChecker = new(
        StringComparer.Ordinal
    )
    {
        ["NoIgnoreAttributeTests"] = "HygieneGuards.NoIgnoreAttribute(",
        ["NoLegacyAssertTests"] = "HygieneGuards.NoLegacyAsserts(",
        ["NoSkipUnderCiTests"] = "HygieneGuards.NoSkipUnderCi(",
        ["NoUnsynchronisedAssertAfterStartTests"] =
            "HygieneGuards.NoUnsynchronisedAssertAfterStart(",
    };

    [TestCaseSource(nameof(GuardedFolders))]
    public void SharedHygieneGuards_CallTheShippedChecker(string folder)
    {
        var tests = Path.Combine(MetaProject(folder), "Tests");

        var problems = new List<string>();
        foreach (var (name, call) in CallsTheShippedChecker)
        {
            var path = Path.Combine(tests, name + ".cs");
            if (!File.Exists(path))
                continue;
            var text = File.ReadAllText(path);
            if (
                !text.Contains(call, StringComparison.Ordinal)
                || text.Contains("[GeneratedRegex", StringComparison.Ordinal)
            )
                problems.Add($"{name}: call {call}...) and declare no regex");
        }

        problems
            .Should()
            .BeEmpty(
                $"a shared hygiene guard in {folder} calls the checker Trax.Core.Testing ships, so "
                    + $"a pattern added there reaches every folder. See {Adr}. Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    [Test]
    public void Exemptions_NameADotnetFolder_AndCarryAReason()
    {
        var dotnet = CiFolders.Dotnet.ToHashSet(StringComparer.Ordinal);

        var problems = WithoutMetaProject
            .Where(pair =>
                !dotnet.Contains(pair.Key)
                || !(
                    pair.Value.StartsWith("Exempt: ", StringComparison.Ordinal)
                    || pair.Value.StartsWith("Deferred: ", StringComparison.Ordinal)
                )
                || Directory.Exists(MetaProject(pair.Key))
            )
            .Select(pair => pair.Key)
            .ToList();

        problems
            .Should()
            .BeEmpty(
                "an exemption names a .NET folder CI builds, has no Tests.Meta (or it is stale), and "
                    + $"starts 'Exempt: ' or 'Deferred: ' with its reason. See {Adr}. Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    [Test]
    public void EveryTraxFolder_IsOneCiBuilds()
    {
        var known = CiFolders.All.ToHashSet(StringComparer.Ordinal);

        var unknown = Directory
            .GetDirectories(MonorepoRoot.Path, "Trax.*")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => !known.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToList();

        unknown
            .Should()
            .BeEmpty(
                "a folder with no entry in .github/ci/packages.json is built, tested and guarded by "
                    + $"nothing. Give it an entry. See {Adr}. Folders:\n  "
                    + string.Join("\n  ", unknown)
            );
    }

    [Test]
    public void EveryAdrCorpus_IsOneTheAdrGuardChecks() =>
        AssertEveryCorpusChecked(MonorepoRoot.Path, CiFolders.All, CiFolders.AdrRoots);

    [Test]
    public async Task EveryAdrCorpus_FailsOnACorpusWithNoAdrEntry()
    {
        using var repo = await new SyntheticRepo()
            .WriteAsync("Trax.Thing/docs/adr/README.md", "# Decisions")
            .ConfigureAwait(false);
        await repo.WriteAsync("Trax.Thing/docs/adr/0001-a-choice.md", "---\n---\n")
            .ConfigureAwait(false);
        await repo.WriteAsync("Trax.Empty/docs/adr/README.md", "None yet.").ConfigureAwait(false);

        var act = () =>
            AssertEveryCorpusChecked(
                repo.Root,
                ["Trax.Thing", "Trax.Empty"],
                new Dictionary<string, string>(StringComparer.Ordinal)
            );

        act.Should()
            .Throw<AssertionException>()
            .WithMessage("*Trax.Thing/docs/adr*")
            .Where(e => !e.Message.Contains("Trax.Empty", StringComparison.Ordinal));
    }

    // A corpus with at least one ADR needs an adr entry naming it. One with none yet (Trax.Analyzers
    // today) has none, because the guard fails a corpus it finds empty.
    private static void AssertEveryCorpusChecked(
        string root,
        IEnumerable<string> folders,
        IReadOnlyDictionary<string, string> adrRoots
    )
    {
        var missed = folders
            .SelectMany(folder =>
                new[] { "docs/adr", "adr" }
                    .Select(corpus => (Folder: folder, Corpus: corpus))
                    .Where(found =>
                    {
                        var dir = Path.Combine(root, found.Folder, found.Corpus);
                        return Directory.Exists(dir)
                            && Directory
                                .EnumerateFiles(dir, "*.md")
                                .Any(path => AdrFileName.IsMatch(Path.GetFileName(path)));
                    })
            )
            .Where(found =>
                !adrRoots.TryGetValue(found.Folder, out var adrRoot)
                || !string.Equals(adrRoot, found.Corpus, StringComparison.Ordinal)
            )
            .Select(found => $"{found.Folder}/{found.Corpus}")
            .ToList();

        missed
            .Should()
            .BeEmpty(
                "a folder whose ADR corpus holds an ADR has an adr entry in .github/ci/packages.json "
                    + "whose adr-root names it, or CI's adr-guard job never reads it and a malformed "
                    + $"ADR merges. See {Adr}. Unchecked:\n  "
                    + string.Join("\n  ", missed)
            );
    }

    [TestCaseSource(nameof(GuardedFolders))]
    public void AgentsMd_NamesEveryGuardOfTheFoldersOwn(string folder)
    {
        // A folder with guards of its own and no AGENTS.md has every one of them reported as
        // unnamed.
        var agents = File.Exists(AgentsMd(folder))
            ? File.ReadAllText(AgentsMd(folder))
            : string.Empty;

        var projects = GuardProjectsOutsideMeta
            .GetValueOrDefault(folder, [])
            .Select(project => MonorepoRoot.Combine(folder, project))
            .Prepend(MetaProject(folder));

        var unnamed = projects
            .SelectMany(project => Directory.GetFiles(Path.Combine(project, "Tests"), "*Tests.cs"))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Where(name =>
                !Shared.Contains(name, StringComparer.Ordinal)
                && !agents.Contains($"`{name}`", StringComparison.Ordinal)
            )
            .Order(StringComparer.Ordinal)
            .ToList();

        unnamed
            .Should()
            .BeEmpty(
                $"{Relative(AgentsMd(folder))} names, in backticks, every guard in its Tests.Meta "
                    + "that is not one of the shared set, so a reader learns the folder's own rules "
                    + $"from it. See {Adr}. Not named:\n  "
                    + string.Join("\n  ", unnamed)
            );
    }

    [Test]
    public void AgentsMd_GuardSections_NameRealGuards_AndCountNone()
    {
        var known = Directory
            .GetFiles(MonorepoRoot.Path, "*Tests.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        var problems = new List<string>();

        foreach (
            var file in Directory.GetFiles(
                MonorepoRoot.Path,
                "AGENTS.md",
                SearchOption.AllDirectories
            )
        )
        {
            if (IsBuildOutput(file))
                continue;

            var section = GuardsSection(File.ReadAllText(file));
            if (section.Length == 0)
                continue;

            foreach (
                var name in GuardName.Matches(section).Select(match => match.Groups["name"].Value)
            )
            {
                if (!known.Contains(name))
                    problems.Add(
                        $"{Relative(file)}: `{name}` names no test class in the repository"
                    );
            }

            foreach (var count in Count.Matches(section).Select(match => match.Value))
                problems.Add($"{Relative(file)}: '{count}' counts guards; name them instead");
        }

        problems
            .Should()
            .BeEmpty(
                "the Guards section of an AGENTS.md names guards that exist, and never counts them: a "
                    + $"count goes stale with the next guard and nothing notices. See {Adr}. Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    [Test]
    public void AgentsMd_CountsNoDecisions()
    {
        var problems = new List<string>();
        foreach (var file in AgentsFiles())
        {
            var text = File.ReadAllText(file);
            problems.AddRange(
                DecisionCount
                    .Matches(text)
                    .Select(match => $"{Relative(file)}: '{match.Value.Trim()}' counts decisions")
            );
        }

        problems
            .Should()
            .BeEmpty(
                "an AGENTS.md never counts the ADRs that bind its folder: the count was right the day "
                    + "it was written and wrong after the next ADR, and a reader who trusts it stops "
                    + $"reading the index early. Name them, or point at the index. See {Adr}. Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    [Test]
    public void AgentsMd_AndAdrIndexes_LinkOnlyToFilesThatExist()
    {
        var files = AgentsFiles()
            .Concat(
                Directory
                    .GetFiles(MonorepoRoot.Path, "README.md", SearchOption.AllDirectories)
                    .Where(path =>
                        !IsBuildOutput(path)
                        && Relative(Path.GetDirectoryName(path).NotNull())
                            .EndsWith("adr", StringComparison.Ordinal)
                    )
            )
            .ToList();

        var problems = new List<string>();
        foreach (var file in files)
        {
            var text = FencedBlock.Replace(File.ReadAllText(file), string.Empty);
            foreach (
                var target in RelativeLink
                    .Matches(text)
                    .Select(match => match.Groups["target"].Value)
            )
            {
                var path = target.Split('#')[0];
                if (path.Length == 0)
                    continue;
                var full = Path.GetFullPath(
                    Path.Combine(Path.GetDirectoryName(file).NotNull(), path)
                );
                if (!File.Exists(full) && !Directory.Exists(full))
                    problems.Add($"{Relative(file)}: ({target}) resolves to nothing");
            }
        }

        files.Should().NotBeEmpty("the scan found no AGENTS.md, so it checked nothing");
        problems
            .Should()
            .BeEmpty(
                "a relative link in an AGENTS.md or an ADR index resolves from the file it is in; a "
                    + "link left over from the per-repository layout sends a reader to nothing. See "
                    + $"{Adr}. Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    private static IEnumerable<string> AgentsFiles() =>
        Directory
            .GetFiles(MonorepoRoot.Path, "AGENTS.md", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path));

    private static string MetaProject(string folder)
    {
        var name = folder.Split('/')[0];
        return MonorepoRoot.Combine(folder, "tests", name + ".Tests.Meta");
    }

    private static string AgentsMd(string folder) =>
        MonorepoRoot.Combine(folder.Split('/')[0], "AGENTS.md");

    private static string Relative(string path) =>
        Path.GetRelativePath(MonorepoRoot.Path, path).Replace('\\', '/');

    private static bool IsBuildOutput(string path)
    {
        var parts = Relative(path).Split('/');
        return parts.Any(part => part is "bin" or "obj" or "node_modules" or "target" or ".git");
    }

    // The text under a heading that starts "## Guards", up to the next "## " heading.
    private static string GuardsSection(string markdown)
    {
        var start = markdown.IndexOf("\n## Guards", StringComparison.Ordinal);
        if (start < 0)
            return string.Empty;

        var end = markdown.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return end < 0 ? markdown[start..] : markdown[start..end];
    }

    [GeneratedRegex(
        @"`(?<name>[A-Z][A-Za-z0-9]*Tests)`",
        RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant,
        5_000
    )]
    private static partial Regex GuardName { get; }

    // A number, or a number word, before "name `x`" ("Thirty-one name `effect`") or within two
    // words before "ADRs" or "decisions".
    [GeneratedRegex(
        @"\b(\d+|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|(twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(-\w+)?)\s+(name\s+`|([\w-]+\s+){0,2}(ADRs|decisions)\b)",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant,
        5_000
    )]
    private static partial Regex DecisionCount { get; }

    // A markdown link whose target is relative: not a URL, an anchor or a site path.
    [GeneratedRegex(
        @"\]\((?<target>(?![a-z][a-z0-9+.-]*:|#|/)[^)\s]+)\)",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant,
        5_000
    )]
    private static partial Regex RelativeLink { get; }

    // An ADR's file name: four digits, a dash, the title.
    [GeneratedRegex(@"^\d{4}-.+\.md$", RegexOptions.CultureInvariant, 5_000)]
    private static partial Regex AdrFileName { get; }

    [GeneratedRegex(@"^```.*?^```", RegexOptions.Multiline | RegexOptions.Singleline, 5_000)]
    private static partial Regex FencedBlock { get; }

    // A number, or a number word, within three words before "guard(s)", or an ordinal used to
    // enumerate them ("The twelfth, `X`, ...").
    [GeneratedRegex(
        @"\b(\d+|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty(-\w+)?|thirty)\b(\s+[\w-]+){0,3}\s+guards?\b|\b(eleventh|twelfth|thirteenth|fourteenth|fifteenth|sixteenth|seventeenth|eighteenth|nineteenth|twentieth)\b",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant,
        5_000
    )]
    private static partial Regex Count { get; }
}
