using System.Text.RegularExpressions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The Postgres, RabbitMQ, Caddy and Tailscale references pinned in <c>src/Trax.Cli/Deploy/Images/Dockerfile</c>, read once before the
/// unit tests from the copy beside the test binary, with a parser of the tests' own, so a renderer that names any
/// other image fails the test that renders it.
/// </summary>
[SetUpFixture]
public partial class DeployImagePins
{
    private static Dictionary<string, string>? _pins;

    internal static string Dockerfile =>
        Path.Combine(AppContext.BaseDirectory, "DeployImages", "Dockerfile");

    internal static string Postgres => Pin("postgres");

    internal static string RabbitMq => Pin("rabbitmq");

    internal static string Caddy => Pin("caddy");

    internal static string Tailscale => Pin("tailscale");

    [OneTimeSetUp]
    public async Task ReadPins()
    {
        var pins = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in await File.ReadAllLinesAsync(Dockerfile).ConfigureAwait(false))
        {
            var from = FromLine.Match(line);
            if (from.Success)
                pins.Add(from.Groups["stage"].Value, from.Groups["image"].Value);
        }
        _pins = pins;
    }

    private static string Pin(string stage) =>
        _pins?.GetValueOrDefault(stage)
        ?? throw new AssertionException($"{Dockerfile} pins no '{stage}', or it was not read yet.");

    [GeneratedRegex(
        @"^FROM (?<image>\S+) AS (?<stage>\S+)$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex FromLine { get; }
}
