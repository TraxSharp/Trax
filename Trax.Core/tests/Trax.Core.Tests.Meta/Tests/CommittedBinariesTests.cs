using System.Security.Cryptography;

namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// The repository holds no executable or library binary it did not decide to hold, and each one
/// it does hold is the exact file its publisher released. A binary in a pull request is a diff
/// nobody can review, so the check is its SHA-256 against the publisher's published one.
///
/// <para>Not ADR-enforcing: it pins a supply-chain rule that has no alternative worth weighing; a
/// tool a build needs is fetched or installed, not committed.</para>
/// </summary>
[TestFixture]
public class CommittedBinariesTests
{
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe",
        ".dll",
        ".jar",
        ".so",
        ".dylib",
        ".nupkg",
        ".class",
    };

    /// <summary>
    /// The binaries the repository holds, by path, with the SHA-256 their publisher lists.
    /// </summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        // The Gradle wrapper JAR that `gradlew` runs to fetch Gradle itself. This hash is the one
        // https://gradle.org/release-checksums/ lists for the 8.7 and 8.8 wrapper JARs; the
        // distribution it fetches (8.13) is pinned by distributionSha256Sum beside it.
        ["Trax.Core/plugins/rider-resharper/gradle/wrapper/gradle-wrapper.jar"] =
            "cb0da6751c2b753a16ac168bb354870ebb1e162e9083f116729cec9c781156b8",
    };

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.Ordinal)
    {
        ".git",
        "bin",
        "obj",
        "node_modules",
        "target",
        "TestResults",
        ".gradle",
    };

    [Test]
    public void EveryCommittedBinary_IsAllowed_AndIsThePublishersFile()
    {
        var problems = new List<string>();
        var found = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in Files(MonorepoRoot.Path))
        {
            var rel = Path.GetRelativePath(MonorepoRoot.Path, file).Replace('\\', '/');
            found.Add(rel);
            if (!Allowed.TryGetValue(rel, out var expected))
            {
                problems.Add($"{rel}: a committed binary; fetch or install it instead");
                continue;
            }

            var actual = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                problems.Add($"{rel}: SHA-256 {actual}, not the published {expected}");
        }

        problems.AddRange(
            Allowed
                .Keys.Where(path => !found.Contains(path))
                .Select(path => $"{path}: allowed but gone; drop the entry")
        );

        problems
            .Should()
            .BeEmpty(
                "the repository holds only the binaries CommittedBinariesTests.Allowed names, each "
                    + "matching the SHA-256 its publisher lists. Problems:\n  "
                    + string.Join("\n  ", problems)
            );
    }

    private static IEnumerable<string> Files(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (BinaryExtensions.Contains(Path.GetExtension(file)))
                yield return file;
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedDirectories.Contains(Path.GetFileName(child)))
                continue;
            foreach (var file in Files(child))
                yield return file;
        }
    }
}
