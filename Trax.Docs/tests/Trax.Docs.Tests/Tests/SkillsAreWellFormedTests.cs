using Trax.Skills.Publish;

namespace Trax.Docs.Tests.Tests;

/// <summary>
/// The agent skills under <c>skills/</c> are ready for a release to publish: each passes
/// <see cref="SkillRules"/>, every docs page a skill sends an agent to exists, and the marketplace
/// at the repository root points Claude Code at the branch the Skills workflow writes.
///
/// <para>A skill is read by an agent in someone else's repository, so a link is only useful as
/// a full <c>https://traxsharp.net/docs/...</c> URL, and a link to a page that moved sends the
/// agent to a 404 at the moment it asked for the detail. The skill's own C# fences carry the
/// docs markers and are compiled by <c>CompiledSnippetsTests.cs</c> in Trax.Docs.Snippets.Tests,
/// like any page's.</para>
///
/// <para>Enforces <c>Trax.Docs/adr/0056-agent-skills-are-written-in-the-docs-and-published-from-a-release.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0056-agent-skills-are-written-in-the-docs-and-published-from-a-release.md"
)]
[TestFixture]
public class SkillsAreWellFormedTests
{
    private const string Adr =
        "Trax.Docs/adr/0056-agent-skills-are-written-in-the-docs-and-published-from-a-release.md";

    private const string Site = "https://traxsharp.net";

    private static string SkillsRoot => RepoRoot.Combine("skills");

    [Test]
    public void EverySkill_PassesTheReleaseRules()
    {
        var problems = SkillRules.Check(SkillsRoot).Select(p => p.ToString()).ToList();

        problems
            .Should()
            .BeEmpty(
                "the Skills workflow stages these skills with the same rules and stops on the first broken "
                    + "one, so a skill that breaks them blocks publishing. See "
                    + Adr
                    + ". Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    [Test]
    public async Task Every_skill_is_routed()
    {
        var router = await File.ReadAllTextAsync(Path.Combine(SkillsRoot, Router, "SKILL.md"))
            .ConfigureAwait(false);

        Unrouted(SkillNames(), router)
            .Should()
            .BeEmpty(
                $"an agent reaches a skill through the `{Router}` skill's table, so a skill it does "
                    + $"not name in backticks is never loaded. Add a row to skills/{Router}/SKILL.md. "
                    + $"See {Adr}. Not routed:\n  "
                    + string.Join("\n  ", Unrouted(SkillNames(), router))
            );
    }

    [Test]
    public void Unrouted_NamesASkillTheRouterLeavesOut() =>
        Unrouted(
                ["trax-write-a-train", "trax-new-skill"],
                "| Write a train | `trax-write-a-train` |"
            )
            .Should()
            .Equal("trax-new-skill");

    [Test]
    public async Task EveryDocsLink_InASkill_ResolvesToAPublishedPage()
    {
        var site = await DocsSite.LoadAsync().ConfigureAwait(false);
        var offenders = new List<string>();

        foreach (var file in SkillFiles())
        foreach (
            var target in SkillRules.Links(await File.ReadAllTextAsync(file).ConfigureAwait(false))
        )
        {
            var problem = Check(target, site);
            if (problem is not null)
                offenders.Add(
                    $"{RepoRoot.Relative(file).Replace('\\', '/')} -> {target} ({problem})"
                );
        }

        offenders
            .Should()
            .BeEmpty(
                "a skill is read in another repository, so a docs link is a full "
                    + $"{Site}/docs/... URL to a page this checkout publishes, with an anchor that "
                    + "matches a heading on it. See "
                    + Adr
                    + ". Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public void TheRootMarketplace_IsTheOneTheReleaseExpects()
    {
        var path = Path.Combine(RepoRoot.Monorepo, ".claude-plugin", "marketplace.json");

        File.Exists(path)
            .Should()
            .BeTrue($"`/plugin marketplace add TraxSharp/Trax` reads {path}. See {Adr}.");
        File.ReadAllText(path)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Should()
            .Be(
                Stager.MarketplaceJson(),
                "the marketplace on main names the plugin, and the plugin's source is the "
                    + $"`{Stager.Branch}` branch the Skills workflow writes. Regenerate it with "
                    + "`dotnet run --project Trax.Docs/tools/Trax.Skills.Publish -- marketplace`. See "
                    + Adr
            );
    }

    [TestCase("/docs/getting-started", "site-relative")]
    [TestCase("https://traxsharp.net/docs/no-such-page", "no published page")]
    [TestCase("https://traxsharp.net/docs/getting-started#no-such-heading", "no such heading")]
    [TestCase("http://traxsharp.net/docs/getting-started", "https")]
    public async Task Check_RefusesWhatAnAgentCannotFollow(string target, string problem) =>
        Check(target, await DocsSite.LoadAsync().ConfigureAwait(false)).Should().Contain(problem);

    [TestCase("https://traxsharp.net/docs/getting-started")]
    [TestCase("https://traxsharp.net/roadmap")]
    [TestCase("https://github.com/TraxSharp/Trax")]
    [TestCase("more.md")]
    [TestCase("#steps")]
    public async Task Check_AcceptsWhatAnAgentCanFollow(string target) =>
        Check(target, await DocsSite.LoadAsync().ConfigureAwait(false)).Should().BeNull();

    /// <summary>The skill every other one is reached through.</summary>
    private const string Router = "trax";

    private static IEnumerable<string> SkillNames() =>
        Directory
            .EnumerateDirectories(SkillsRoot)
            .Where(dir => File.Exists(Path.Combine(dir, "SKILL.md")))
            .Select(dir => Path.GetFileName(dir))
            .Order(StringComparer.Ordinal);

    private static List<string> Unrouted(IEnumerable<string> skills, string router) =>
        skills
            .Where(name =>
                !string.Equals(name, Router, StringComparison.Ordinal)
                && !router.Contains($"`{name}`", StringComparison.Ordinal)
            )
            .ToList();

    private static IEnumerable<string> SkillFiles() =>
        Directory.Exists(SkillsRoot)
            ? Directory
                .EnumerateFiles(SkillsRoot, "*.md", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
            : [];

    private static string? Check(string target, DocsSite site)
    {
        if (target.StartsWith('/'))
            return "site-relative; an agent outside traxsharp.net cannot follow it, write "
                + Site
                + target;
        if (target.StartsWith("http://traxsharp.net", StringComparison.Ordinal))
            return "use https";
        if (!target.StartsWith(Site + "/docs", StringComparison.Ordinal))
            return null;

        var path = target[Site.Length..];
        var hash = path.IndexOf('#', StringComparison.Ordinal);
        var anchor = hash < 0 ? null : path[(hash + 1)..];
        var file = site.Resolve(hash < 0 ? path : path[..hash]);
        if (file is null)
            return "no published page at this path";
        if (anchor is not null && !site.HeadingIds(file).Contains(Uri.UnescapeDataString(anchor)))
            return $"no such heading on {file}";
        return null;
    }
}
