using System.Text.RegularExpressions;
using AwesomeAssertions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The Postgres and RabbitMQ that CI's jobs run as service containers are named in <c>.github/workflows/ci.yml</c>
/// inside expressions no Dependabot ecosystem reads, so they are pinned again in <c>.github/ci/services/Dockerfile</c>,
/// which is never built and which Dependabot's docker ecosystem bumps. A bump there fails here until ci.yml names the
/// same reference; a hand edit of ci.yml fails here until the Dockerfile follows it.
/// </summary>
public partial class CiServiceImagesTests
{
    private static string CiFile(string name) =>
        Path.Combine(AppContext.BaseDirectory, "CiServices", name);

    [Test]
    public async Task Every_service_image_ci_runs_is_the_one_the_dockerfile_pins()
    {
        var pins = await PinsAsync().ConfigureAwait(false);
        var named = ServiceImage
            .Matches(await File.ReadAllTextAsync(CiFile("ci.yml")).ConfigureAwait(false))
            .Select(m => m.Groups["image"].Value)
            .ToList();

        named.Should().NotBeEmpty("ci.yml runs Postgres and RabbitMQ as service containers");
        named
            .Should()
            .AllSatisfy(image =>
                pins.Values.Should()
                    .Contain(
                        image,
                        "ci.yml must run the images .github/ci/services/Dockerfile pins, which is what Dependabot bumps; "
                            + "copy the reference from one to the other"
                    )
            );
        named
            .Should()
            .Contain(pins["postgres"], "every pin is one ci.yml runs")
            .And.Contain(pins["rabbitmq"], "every pin is one ci.yml runs");
    }

    [Test]
    public async Task Postgres_and_RabbitMQ_are_pinned_by_their_major_and_a_digest()
    {
        var pins = await PinsAsync().ConfigureAwait(false);

        pins["postgres"].Should().MatchRegex("^postgres:17@sha256:[0-9a-f]{64}$");
        pins["rabbitmq"].Should().MatchRegex("^rabbitmq:4-management@sha256:[0-9a-f]{64}$");
    }

    [Test]
    public async Task Dependabot_bumps_the_pins_and_leaves_a_major_to_a_person()
    {
        var config = (
            await File.ReadAllTextAsync(
                    Path.Combine(AppContext.BaseDirectory, "DeployImages", "dependabot.yml")
                )
                .ConfigureAwait(false)
        ).ReplaceLineEndings("\n");

        foreach (var entry in new[] { DockerEntry, ComposeEntry })
        {
            var match = entry.Match(config);
            match.Success.Should().BeTrue($"an entry in .github/dependabot.yml matches {entry}");
            match
                .Groups["rest"]
                .Value.Should()
                .Contain(
                    "update-types: [\"version-update:semver-major\"]",
                    "CI, the compose files and the deploys stay on one Postgres and RabbitMQ major, taken by hand"
                );
        }
    }

    private static async Task<Dictionary<string, string>> PinsAsync()
    {
        var pins = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var line in await File.ReadAllLinesAsync(CiFile("Dockerfile")).ConfigureAwait(false)
        )
        {
            var from = FromLine.Match(line);
            if (from.Success)
                pins.Add(from.Groups["stage"].Value, from.Groups["image"].Value);
        }
        return pins;
    }

    [GeneratedRegex(
        @"^FROM (?<image>\S+) AS (?<stage>\S+)$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex FromLine { get; }

    // A quoted reference on a service's image line: image: ${{ ... && 'postgres:17@sha256:...' || '' }}.
    [GeneratedRegex(
        @"^\s+image:.*'(?<image>[^'\s]+:[^'\s]+)'",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ServiceImage { get; }

    // One entry of the updates list: its first line, its lines up to the directory, then the rest of its body.
    [GeneratedRegex(
        "^  - package-ecosystem: \"docker\"\\n(    .*\\n)*?    directory: \"/\\.github/ci/services\"\\n(?<rest>(    .*\\n)*)",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex DockerEntry { get; }

    [GeneratedRegex(
        "^  - package-ecosystem: \"docker-compose\"\\n(?<rest>(    .*\\n)*)",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ComposeEntry { get; }
}
