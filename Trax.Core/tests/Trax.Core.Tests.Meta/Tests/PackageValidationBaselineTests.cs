namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// Every folder validates its packages against the same release, and a shipped package does not
/// turn validation off. One release ships every package at one version, so a folder whose
/// baseline lags the others compares against a release older than the one users have.
///
/// <para>
/// The baseline is bumped by hand after each release (the root <c>AGENTS.md</c>, Releases). This
/// cannot check it against the newest <c>v*</c> tag, because CI checks out two commits and no
/// tags; it checks that the folders agree, so a bump that missed one fails here.
/// </para>
///
/// <para>Enforces <c>Trax.Docs/adr/0033-a-package-validates-against-its-last-release.md</c>.</para>
/// </summary>
[Property("adr", "Trax.Docs/adr/0033-a-package-validates-against-its-last-release.md")]
[TestFixture]
public class PackageValidationBaselineTests
{
    /// <summary>
    /// Packages not yet on nuget.org, which have nothing to validate against. Each goes from here,
    /// and from its csproj's <c>EnablePackageValidation</c> false, in the change after the release
    /// that first ships it.
    /// </summary>
    private static readonly HashSet<string> Unreleased = new(StringComparer.Ordinal);

    [Test]
    public void EveryFolder_ValidatesAgainstTheSameRelease()
    {
        var baselines = BuildProps()
            .SelectMany(file =>
                XDocument
                    .Load(file)
                    .Descendants("PackageValidationBaselineVersion")
                    .Select(element => (File: Relative(file), Version: element.Value.Trim()))
            )
            .ToList();

        baselines.Should().NotBeEmpty("no Directory.Build.props sets a validation baseline");
        baselines
            .Select(baseline => baseline.Version)
            .Distinct(StringComparer.Ordinal)
            .Should()
            .ContainSingle(
                "one release ships every package, so every folder's baseline is the version last "
                    + "released; bump them together after a release. Baselines:\n  "
                    + string.Join("\n  ", baselines.Select(b => $"{b.File}: {b.Version}"))
            );
    }

    [Test]
    public void NoReleasedPackage_TurnsValidationOff()
    {
        var offenders = Directory
            .GetDirectories(MonorepoRoot.Path, "Trax.*")
            .SelectMany(folder =>
                new[] { Path.Combine(folder, "src"), Path.Combine(folder, "dotnet", "src") }
            )
            .Where(Directory.Exists)
            .SelectMany(src => Directory.GetFiles(src, "*.csproj", SearchOption.AllDirectories))
            .Where(project =>
                !Unreleased.Contains(Path.GetFileNameWithoutExtension(project))
                && XDocument
                    .Load(project)
                    .Descendants("EnablePackageValidation")
                    .Any(element =>
                        string.Equals(
                            element.Value.Trim(),
                            "false",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
            )
            .Select(Relative)
            .ToList();

        offenders
            .Should()
            .BeEmpty(
                "a package on nuget.org validates against its last release. Only one not yet "
                    + "released turns validation off, and it is listed in "
                    + $"{nameof(PackageValidationBaselineTests)}.{nameof(Unreleased)} until the "
                    + "release after it ships. Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    private static IEnumerable<string> BuildProps() =>
        Directory
            .GetDirectories(MonorepoRoot.Path, "Trax.*")
            .SelectMany(folder => new[] { folder, Path.Combine(folder, "dotnet") })
            .Select(folder => Path.Combine(folder, "Directory.Build.props"))
            .Where(File.Exists);

    private static string Relative(string path) =>
        Path.GetRelativePath(MonorepoRoot.Path, path).Replace('\\', '/');
}
