namespace Trax.Docs.Tests.Tests;

/// <summary>
/// Every published page's <c>source:</c> paths exist: not only the SDK reference pages, which
/// <see cref="SdkReferenceFrontMatterTests"/> also requires to state them, but every how-to,
/// explanation and console page that names the code it describes. The site links each entry to
/// GitHub, so a moved or deleted file is a dead link on the page.
///
/// <para>Enforces <c>Trax.Docs/adr/0050-docs-pages-are-typed-and-their-code-is-checked-against-the-code.md</c>.</para>
/// </summary>
[Property(
    "adr",
    "Trax.Docs/adr/0050-docs-pages-are-typed-and-their-code-is-checked-against-the-code.md"
)]
[TestFixture]
public class SourcePathsExistTests
{
    private const string Adr =
        "Trax.Docs/adr/0050-docs-pages-are-typed-and-their-code-is-checked-against-the-code.md";

    [Test]
    public async Task Every_PublishedPage_SourcePathExists()
    {
        var offenders = new List<string>();
        var stating = 0;
        foreach (var page in RepoRoot.PublishedPages())
        {
            var frontMatter = await FrontMatter.OfPageAsync(page).ConfigureAwait(false);
            if (frontMatter.List("source").Count > 0)
                stating++;
            offenders.AddRange(SourcePaths.Problems(frontMatter).Select(p => $"{page}  -> {p}"));
        }

        stating.Should().BeGreaterThan(100, "the walk reads the published pages' front matter");
        offenders
            .Should()
            .BeEmpty(
                "every `source:` entry on a published page is a forward-slash path relative to "
                    + "the repository root that exists. Update it when the file moves, or drop it "
                    + $"when the file is gone. See {Adr} and /docs/contributing/writing-docs. "
                    + "Wrong:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [Test]
    public void Problems_ReadEveryEntry()
    {
        var frontMatter = FrontMatter.Of(
            "---\ntype: how-to\nsource:\n  - Trax.Docs/index.md\n  - Trax.Nope/x.cs\n  - /etc\n  - ../x\n---\n"
        );

        SourcePaths
            .Problems(frontMatter)
            .Should()
            .HaveCount(3)
            .And.Contain(p => p.Contains("Trax.Nope/x.cs does not exist", StringComparison.Ordinal))
            .And.Contain(p => p.Contains("/etc is not", StringComparison.Ordinal))
            .And.Contain(p => p.Contains("../x is not", StringComparison.Ordinal));
    }
}
