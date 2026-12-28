using System.Text.Json;

namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// The devcontainer in <c>Trax.Effect/.devcontainer</c> can restore what it opens. Its projects reference
/// folders beside Trax.Effect and the root's <c>Directory.Packages.props</c> and <c>global.json</c>, so the
/// container mounts the repository root and works in it, restores a solution that exists, and runs the SDK
/// <c>global.json</c> pins (it says <c>rollForward: disable</c>, so any other SDK refuses the repository).
///
/// <para>Not ADR-enforcing: it keeps a developer convenience in step with the repository layout and the SDK
/// pin; no alternative was weighed for an ADR to record.</para>
/// </summary>
[TestFixture]
public partial class DevcontainerTests
{
    private static readonly string Folder = MonorepoRoot.Combine("Trax.Effect", ".devcontainer");

    [Test]
    public async Task It_mounts_the_repository_root_and_works_there()
    {
        var compose = await File.ReadAllTextAsync(Path.Combine(Folder, "docker-compose.yml"))
            .ConfigureAwait(false);
        var mount = Mount.Match(compose);
        mount.Success.Should().BeTrue("the app service mounts a folder at /workspace");
        Path.GetFullPath(Path.Combine(Folder, mount.Groups["source"].Value))
            .TrimEnd(Path.DirectorySeparatorChar)
            .Should()
            .Be(
                MonorepoRoot.Path.TrimEnd(Path.DirectorySeparatorChar),
                "Trax.Effect's projects reference Trax.Core, Trax.Analyzers and the root's package pins and SDK, "
                    + "which a mount of Trax.Effect alone leaves out"
            );

        using var json = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(Folder, "devcontainer.json"))
                .ConfigureAwait(false)
        );
        json.RootElement.GetProperty("workspaceFolder")
            .GetString()
            .Should()
            .Be("/workspace", "the container works in the mounted repository, not in /");

        var restore = Restore.Match(
            json.RootElement.GetProperty("postCreateCommand").GetString() ?? ""
        );
        restore.Success.Should().BeTrue("postCreateCommand restores one named solution");
        File.Exists(MonorepoRoot.Combine(restore.Groups["solution"].Value.Split('/')))
            .Should()
            .BeTrue($"{restore.Groups["solution"].Value} is a solution in the repository");
    }

    [Test]
    public async Task It_runs_the_SDK_global_json_pins()
    {
        using var global = JsonDocument.Parse(
            await File.ReadAllTextAsync(MonorepoRoot.Combine("global.json")).ConfigureAwait(false)
        );
        var pinned = global.RootElement.GetProperty("sdk").GetProperty("version").GetString();

        var dockerfile = await File.ReadAllTextAsync(Path.Combine(Folder, "Dockerfile"))
            .ConfigureAwait(false);
        var sdk = SdkImage.Match(dockerfile);
        sdk.Success.Should()
            .BeTrue("the Dockerfile builds FROM mcr.microsoft.com/dotnet/sdk:<version>@<digest>");
        sdk.Groups["tag"]
            .Value.Should()
            .Be(
                pinned,
                "global.json pins the SDK with rollForward: disable, so the image's tag is that exact version; "
                    + "bump both together"
            );
    }

    [GeneratedRegex(
        @"^\s*-\s*(?<source>[^:\s]+):/workspace(:\w+)?\s*$",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex Mount { get; }

    [GeneratedRegex(
        @"^dotnet restore (?<solution>\S+\.slnx)$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex Restore { get; }

    [GeneratedRegex(
        @"^FROM mcr\.microsoft\.com/dotnet/sdk:(?<tag>[^@\s]+)@sha256:[0-9a-f]{64}\s*$",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex SdkImage { get; }
}
