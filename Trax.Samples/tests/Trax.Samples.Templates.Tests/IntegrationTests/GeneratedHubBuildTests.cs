using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.Samples.Templates.Tests.Utils;

namespace Trax.Samples.Templates.Tests.IntegrationTests;

/// <summary>
/// What <c>trax generate</c> writes from a schema, a hub scaffolded from the template packed from this commit and
/// the trains library beside it, builds. It catches the template changing under the Program.cs patch, which a toy
/// Program.cs cannot. The hub restores the Trax packages from <see cref="ScaffoldFeed"/> and everything else from
/// what this repository's restore already downloaded, so the test downloads nothing.
/// </summary>
[TestFixture]
public class GeneratedHubBuildTests
{
    private TemplateHive? _hive;

    [OneTimeSetUp]
    public async Task InstallTheTemplate() =>
        _hive = await TemplateHive.InstallAsync().ConfigureAwait(false);

    [OneTimeTearDown]
    public void TearDown() => _hive?.Dispose();

    [Test]
    public async Task A_generated_hub_builds()
    {
        var hive = _hive.NotNull();
        var output = Path.Combine(hive.Root, "out");
        var generate = await hive.TraxAsync(
                hive.Root,
                "generate",
                "--schema",
                Path.Combine(
                    TestContext.CurrentContext.TestDirectory,
                    "Fixtures",
                    "Schemas",
                    "simple.graphql"
                ),
                "--output",
                output,
                "--name",
                "Demo"
            )
            .ConfigureAwait(false);
        generate.ExitCode.Should().Be(0, generate.Output);
        (
            await File.ReadAllTextAsync(Path.Combine(output, "Demo.Trains", "Demo.Trains.csproj"))
                .ConfigureAwait(false)
        )
            .Should()
            .NotContain("*", "the trains library takes the hub's exact Trax versions");

        var build = await hive.DotnetAsync(
                output,
                "build",
                Path.Combine(output, "Demo.Hub"),
                "-nologo"
            )
            .ConfigureAwait(false);

        build.ExitCode.Should().Be(0, $"the generated hub compiles:\n{Errors(build.Output)}");
    }

    private static string Errors(string output) =>
        string.Join(
            '\n',
            output
                .Split('\n')
                .Where(l => l.Contains(" error ", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .Take(20)
        );
}
