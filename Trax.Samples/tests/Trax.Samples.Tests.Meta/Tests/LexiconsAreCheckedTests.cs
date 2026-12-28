namespace Trax.Samples.Tests.Meta.Tests;

/// <summary>
/// Every <c>.lexicon</c> in this folder has a test that holds the machines its features derive to the files committed in
/// <c>machines/</c>, all of them: each <c>.ir.json</c>, <c>host.json</c>, <c>access.txt</c> and <c>glossary.json</c>. A
/// sample's test calls <c>CommittedMachines.AssertCurrentAsync</c> (Trax.StateMachine.Testing) from a test project
/// that copies the sample's <c>features/</c>. The book's Shopfront, its own solution, either calls it too or has a test
/// file that reads every one of the files itself. <c>access.txt</c> is the file a reviewer reads for who may do what,
/// and its check is the one that fails when it is stale.
///
/// <para>Enforces <c>Trax.Docs/adr/0058-features-and-a-glossary-are-a-source-of-machines.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0058-features-and-a-glossary-are-a-source-of-machines.md")]
[TestFixture]
public class LexiconsAreCheckedTests
{
    private const string Helper = "CommittedMachines.AssertCurrentAsync(";

    private static readonly string[] DerivedFiles =
    [
        ".ir.json\"",
        "\"host.json\"",
        "\"access.txt\"",
        "\"glossary.json\"",
    ];

    [Test]
    public async Task Every_lexicon_has_a_test_that_checks_every_derived_file()
    {
        var lexicons = Directory
            .EnumerateFiles(RepoRoot.Path, "*.lexicon", SearchOption.AllDirectories)
            .Where(p => !Excluded(p))
            .Order(StringComparer.Ordinal)
            .ToList();

        var offenders = new List<string>();
        foreach (var lexicon in lexicons)
        {
            var rel = RepoRoot.Relative(lexicon).Replace('\\', '/');
            var parts = rel.Split('/');
            if (parts is ["samples", var sample, "features", _])
            {
                if (!await SampleCallsTheHelperAsync(sample).ConfigureAwait(false))
                    offenders.Add(
                        $"{rel}: no test project that copies samples/{sample}/features calls {Helper}...)."
                    );
            }
            else if (parts is ["book", var project, "features", _])
            {
                if (!await BookChecksEveryFileAsync(project).ConfigureAwait(false))
                    offenders.Add(
                        $"{rel}: no test file under book/{project}/tests calls {Helper}...) or reads "
                            + "every one of its IRs, host.json, access.txt and glossary.json."
                    );
            }
            else
                offenders.Add(
                    $"{rel}: a lexicon outside samples/<sample>/features or book/<project>/features, which this "
                        + "guard does not know how to find the test of."
                );
        }

        lexicons
            .Should()
            .HaveCountGreaterThan(
                2,
                "CheckIn, SupportDesk and the book's Shopfront each have a lexicon. Fewer means one was removed, "
                    + "in which case lower this floor, or this guard no longer finds them"
            );
        offenders
            .Should()
            .BeEmpty(
                "every lexicon's committed machines must be checked against what its features derive, access.txt "
                    + "included. See Trax.Docs/adr/0058-features-and-a-glossary-are-a-source-of-machines.md:\n"
                    + string.Join('\n', offenders)
            );
    }

    // A test project that copies the sample's features, with a call to the helper among its sources.
    private static async Task<bool> SampleCallsTheHelperAsync(string sample)
    {
        foreach (var project in SourceFiles.Projects("tests"))
        {
            var text = (await File.ReadAllTextAsync(project).ConfigureAwait(false)).Replace(
                '\\',
                '/'
            );
            if (!text.Contains($"samples/{sample}/features", StringComparison.Ordinal))
                continue;
            foreach (
                var source in Directory.EnumerateFiles(
                    Path.GetDirectoryName(project) ?? RepoRoot.Path,
                    "*.cs",
                    SearchOption.AllDirectories
                )
            )
            {
                if (Excluded(source))
                    continue;
                var code = SourceText.StripCommentsAndStrings(
                    await File.ReadAllTextAsync(source).ConfigureAwait(false)
                );
                if (code.Contains(Helper, StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    // One test file of the book's project that calls the helper or reads every derived file, outside a comment.
    private static async Task<bool> BookChecksEveryFileAsync(string project)
    {
        foreach (var source in SourceFiles.CSharp(Path.Combine("book", project, "tests")))
        {
            var code = string.Join(
                '\n',
                (await File.ReadAllLinesAsync(source).ConfigureAwait(false)).Where(l =>
                    !l.TrimStart().StartsWith("//", StringComparison.Ordinal)
                )
            );
            if (
                code.Contains(Helper, StringComparison.Ordinal)
                || DerivedFiles.All(f => code.Contains(f, StringComparison.Ordinal))
            )
                return true;
        }
        return false;
    }

    private static bool Excluded(string path)
    {
        var s = Path.DirectorySeparatorChar;
        return path.Contains($"{s}bin{s}", StringComparison.Ordinal)
            || path.Contains($"{s}obj{s}", StringComparison.Ordinal)
            || path.Contains($"{s}node_modules{s}", StringComparison.Ordinal);
    }
}
