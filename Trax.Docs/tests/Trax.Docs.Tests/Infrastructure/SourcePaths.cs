namespace Trax.Docs.Tests.Infrastructure;

/// <summary>
/// The rule for a page's <c>source:</c> front matter, which the site renders as links to GitHub:
/// each entry is a forward-slash path, relative to the repository root, that exists.
/// </summary>
internal static class SourcePaths
{
    /// <summary>What is wrong with each of the page's <c>source</c> entries; empty when nothing is.</summary>
    public static IEnumerable<string> Problems(FrontMatter frontMatter)
    {
        foreach (var source in frontMatter.List("source"))
        {
            if (
                source.Length == 0
                || source.StartsWith('/')
                || source.Contains('\\', StringComparison.Ordinal)
                || source.Split('/').Contains("..", StringComparer.Ordinal)
            )
                yield return $"source {source} is not a forward-slash path relative to the repository root";
            else if (!RepoRoot.ExistsInMonorepo(source))
                yield return $"source {source} does not exist";
        }
    }
}
