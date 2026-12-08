using System.Text.Json;
using AwesomeAssertions;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The outside projects <c>MachineGenerateFromPackedToolTests</c> installs the engine's tarball into
/// (<c>Fixtures/OutsideProject</c>) pin each direct package at the version the engine's own lockfile resolves, so a
/// client is typechecked and its hooks are run with the TypeScript, React and vitest the engine is built and tested
/// with. The fixtures are committed with lockfiles so the tests download nothing while they run; this keeps those
/// direct pins from drifting away from the engine's when one of the two is bumped alone. Packages they pull in
/// transitively resolve on their own and may differ from the engine's.
/// </summary>
[TestFixture]
public class OutsideProjectPinsTests
{
    [TestCase("Typecheck")]
    [TestCase("Hooks")]
    public async Task An_outside_project_pins_the_versions_the_engine_resolves(string fixture)
    {
        var root = RepoRoot();
        var engineLock = await ReadAsync(
                Path.Combine(root, "Trax.StateMachine", "ts", "package-lock.json")
            )
            .ConfigureAwait(false);
        var project = Path.Combine(
            root,
            "Trax.Cli",
            "tests",
            "Trax.Cli.Tests",
            "Fixtures",
            "OutsideProject",
            fixture
        );
        var pins = (await ReadAsync(Path.Combine(project, "package.json")).ConfigureAwait(false))
            .RootElement.GetProperty("devDependencies")
            .EnumerateObject()
            .ToList();
        var fixtureLock = await ReadAsync(Path.Combine(project, "package-lock.json"))
            .ConfigureAwait(false);

        pins.Should().NotBeEmpty();
        foreach (var pin in pins)
        {
            var engine = Resolved(engineLock, pin.Name);
            pin.Value.GetString()
                .Should()
                .Be(
                    engine,
                    $"{fixture} pins {pin.Name} at the version Trax.StateMachine/ts/package-lock.json resolves"
                );
            Resolved(fixtureLock, pin.Name)
                .Should()
                .Be(engine, $"{fixture}'s lockfile resolves {pin.Name} at its pin");
        }
    }

    private static string? Resolved(JsonDocument lockfile, string name) =>
        lockfile
            .RootElement.GetProperty("packages")
            .TryGetProperty($"node_modules/{name}", out var p)
            ? p.GetProperty("version").GetString()
            : null;

    private static async Task<JsonDocument> ReadAsync(string path) =>
        JsonDocument.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(false));

    private static string RepoRoot()
    {
        for (
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            dir is not null;
            dir = dir.Parent
        )
        {
            if (
                File.Exists(Path.Combine(dir.FullName, "global.json"))
                && Directory.Exists(Path.Combine(dir.FullName, "Trax.Cli"))
            )
                return dir.FullName;
        }
        throw new InvalidOperationException($"No repository above {AppContext.BaseDirectory}.");
    }
}
