using System.Text.RegularExpressions;
using AwesomeAssertions;
using Trax.Cli.Deploy;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The Postgres and RabbitMQ trax deploy runs beside the app are pinned once, in a Dockerfile that is never built and
/// that Dependabot's docker ecosystem bumps, each to the digest of its multi-arch index. The build copies the pins into
/// the tool, so what it renders is what the file says; the render tests in <see cref="DeployComposeTests"/>,
/// <see cref="DeployKubernetesTests"/> and <see cref="DeployPodmanTests"/> compare against the file.
/// </summary>
public partial class DeployImagesTests
{
    [Test]
    public void Postgres_is_pinned_by_its_major_and_a_digest() =>
        DeployImagePins
            .Postgres.Should()
            .MatchRegex("^docker\\.io/library/postgres:17@sha256:[0-9a-f]{64}$");

    [Test]
    public void RabbitMQ_is_pinned_by_its_major_and_a_digest() =>
        DeployImagePins
            .RabbitMq.Should()
            .MatchRegex("^docker\\.io/library/rabbitmq:4@sha256:[0-9a-f]{64}$");

    [Test]
    public void The_tool_renders_the_pins_it_was_built_with()
    {
        DeployImages.Postgres.Should().Be(DeployImagePins.Postgres);
        DeployImages.RabbitMq.Should().Be(DeployImagePins.RabbitMq);
    }

    [Test]
    public async Task Dependabot_bumps_the_pins_and_leaves_a_major_to_a_person()
    {
        var config = await File.ReadAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "DeployImages", "dependabot.yml")
            )
            .ConfigureAwait(false);

        var entry = DockerEntry.Match(config.ReplaceLineEndings("\n"));
        entry.Success.Should().BeTrue("a docker entry in .github/dependabot.yml watches the pins");
        entry
            .Groups["rest"]
            .Value.Should()
            .Contain(
                "update-types: [\"version-update:semver-major\"]",
                "a new major is an upgrade of the data"
            );
    }

    // One entry of the updates list: its first line, its lines up to the directory, then the rest of its body.
    [GeneratedRegex(
        "^  - package-ecosystem: \"docker\"\\n(    .*\\n)*?    directory: \"/Trax\\.Cli/src/Trax\\.Cli/Deploy/Images\"\\n(?<rest>(    .*\\n)*)",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex DockerEntry { get; }
}
