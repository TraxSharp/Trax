using AwesomeAssertions;
using Trax.Core.Extensions;
using Trax.Samples.Templates.Tests.Utils;

namespace Trax.Samples.Templates.Tests.IntegrationTests;

/// <summary>
/// <c>trax generate</c> end to end, run as the tool: schema parse, <c>dotnet new trax-hub</c> from the template
/// packed from this commit, the project reference wiring and the Program.cs patch. The template is installed for
/// the tool alone (<see cref="TemplateHive"/>), so this runs everywhere without it installed on the machine. It
/// lives here rather than in Trax.Cli's tests because it needs the template, which Trax.Samples builds downstream
/// of the tool, and so that it downloads nothing while it runs.
/// </summary>
[TestFixture]
public class GenerateFromTemplateTests
{
    private string _outputDir = "";
    private TemplateHive? _hive;

    [OneTimeSetUp]
    public async Task OneTimeSetUp() =>
        _hive = await TemplateHive.InstallAsync().ConfigureAwait(false);

    [OneTimeTearDown]
    public void OneTimeTearDown() => _hive?.Dispose();

    [SetUp]
    public void SetUp()
    {
        _outputDir = Path.Combine(Path.GetTempPath(), $"trax-cli-gen-e2e-{Guid.NewGuid():N}");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_outputDir))
            Directory.Delete(_outputDir, recursive: true);
    }

    [Test]
    public async Task Generate_FromGraphqlSchema_ProducesHubAndTrainsProjects()
    {
        var (exitCode, output) = await GenerateAsync("simple.graphql", _outputDir, "MyApi")
            .ConfigureAwait(false);

        exitCode.Should().Be(0, output);
        Directory.Exists(Path.Combine(_outputDir, "MyApi.Hub")).Should().BeTrue();
        Directory.Exists(Path.Combine(_outputDir, "MyApi.Trains")).Should().BeTrue();
        File.Exists(Path.Combine(_outputDir, "MyApi.Hub", "MyApi.Hub.csproj")).Should().BeTrue();
        File.Exists(Path.Combine(_outputDir, "MyApi.Trains", "MyApi.Trains.csproj"))
            .Should()
            .BeTrue();

        // Hub csproj has the project reference to trains
        var hubCsproj = await File.ReadAllTextAsync(
                Path.Combine(_outputDir, "MyApi.Hub", "MyApi.Hub.csproj")
            )
            .ConfigureAwait(false);
        hubCsproj.Should().Contain("MyApi.Trains.csproj");

        // Hub Program.cs scans the trains assembly
        var programCs = await File.ReadAllTextAsync(
                Path.Combine(_outputDir, "MyApi.Hub", "Program.cs")
            )
            .ConfigureAwait(false);
        programCs.Should().Contain("MyApi.Trains");
    }

    [Test]
    public async Task Generate_TwiceWithForce_OverwritesExistingDirectory()
    {
        var first = await GenerateAsync("simple.graphql", _outputDir, "MyApi")
            .ConfigureAwait(false);
        first.ExitCode.Should().Be(0, first.Output);

        var second = await GenerateAsync("simple.graphql", _outputDir, "MyApi", "--force")
            .ConfigureAwait(false);

        second.ExitCode.Should().Be(0, second.Output);
        Directory.Exists(Path.Combine(_outputDir, "MyApi.Hub")).Should().BeTrue();
    }

    [Test]
    public async Task Handle_HappyPathGraphQL_ParsesAndGenerates()
    {
        var output = Path.Combine(_outputDir, "happy-graphql");

        var (exitCode, stdout) = await GenerateAsync("simple.graphql", output, "HappyGraphQL")
            .ConfigureAwait(false);

        exitCode.Should().Be(0, stdout);
        stdout.Should().Contain("from graphql schema");
        stdout.Should().Contain("Generated Trax project at:");
        stdout.Should().Contain("Next steps");
        Directory.Exists(Path.Combine(output, "HappyGraphQL.Hub")).Should().BeTrue();
        Directory.Exists(Path.Combine(output, "HappyGraphQL.Trains")).Should().BeTrue();
    }

    [Test]
    public async Task Handle_HappyPathOpenApi_ParsesAndGenerates()
    {
        var output = Path.Combine(_outputDir, "happy-openapi");

        var (exitCode, stdout) = await GenerateAsync("petstore.json", output, "HappyOpenApi")
            .ConfigureAwait(false);

        exitCode.Should().Be(0, stdout);
        stdout.Should().Contain("from openapi schema");
        stdout.Should().Contain("Generated Trax project at:");
    }

    private Task<(int ExitCode, string Output)> GenerateAsync(
        string schema,
        string output,
        string name,
        params string[] more
    ) =>
        _hive
            .NotNull()
            .TraxAsync(
                Path.GetTempPath(),
                [
                    "generate",
                    "--schema",
                    FixturePath(schema),
                    "--output",
                    output,
                    "--name",
                    name,
                    .. more,
                ]
            );

    private static string FixturePath(string name) =>
        Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Schemas", name);
}
