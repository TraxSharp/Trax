namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// Every container image the repository builds from or runs locally is pinned by digest, and the local stacks run the
/// broker and database CI runs. Every <c>FROM</c> in every <c>Dockerfile</c>, <c>Containerfile</c> and
/// <c>*.Dockerfile</c> names an image by
/// <c>@sha256:&lt;64 hex&gt;</c>, so a pull cannot change what is built; every folder holding one has
/// a <c>docker</c> entry in <c>.github/dependabot.yml</c>, so the pins move; and every Postgres and RabbitMQ image in
/// a compose file is the one <c>.github/ci/services/Dockerfile</c> pins for CI, so a local run tests against the
/// same broker and database CI does.
///
/// <para>Not ADR-enforcing: digest pins kept current by Dependabot are the repository's supply-chain convention
/// (root <c>AGENTS.md</c>, "Lockfiles"), applied to images; no alternative was weighed for an ADR to record.</para>
/// </summary>
[TestFixture]
public partial class ImagePinsTests
{
    /// <summary>
    /// Images a <c>FROM</c> may name without a digest, by the file they are in and the image without its tag, each
    /// with why.
    /// </summary>
    private static readonly Dictionary<(string File, string Image), string> Unpinned = new()
    {
        [(".github/ci/deploy/Dockerfile", "docker.io/rancher/k3s")] =
            "never pulled: its tag names the k3s release cluster.sh installs, and the installer is held to "
            + "K3S_INSTALL_SHA256 there, so a digest would pin nothing that runs",
    };

    /// <summary>Compose files that are never run, each with why.</summary>
    private static readonly Dictionary<string, string> ComposeNeverRun = new(StringComparer.Ordinal)
    {
        ["Trax.Cli/tests/Trax.Cli.Tests/Fixtures/UnreadableSchemas/compose.yml"] =
            "a file trax generate is shown and must refuse as a schema; nothing starts it",
    };

    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
    {
        ".git",
        "bin",
        "obj",
        "node_modules",
        "target",
        "dist",
        ".next",
    };

    [Test]
    public async Task Every_FROM_is_pinned_by_digest()
    {
        var unpinned = new List<string>();
        foreach (var file in Files(IsImageFile))
        {
            var stages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in await File.ReadAllLinesAsync(file).ConfigureAwait(false))
            {
                var from = From.Match(line);
                if (!from.Success)
                    continue;
                var image = from.Groups["image"].Value;
                // A stage named earlier in the file is built here, not pulled.
                var pinned =
                    stages.Contains(image)
                    || Digest.IsMatch(image)
                    || Unpinned.ContainsKey((Relative(file), WithoutTag(image)));
                if (from.Groups["stage"].Success)
                    stages.Add(from.Groups["stage"].Value);
                if (!pinned)
                    unpinned.Add($"{Relative(file)}: FROM {image}");
            }
        }

        unpinned
            .Should()
            .BeEmpty(
                "every image a Dockerfile builds from is named by digest (<image>:<tag>@sha256:<64 hex>), so a pull "
                    + "cannot change what is built, and Dependabot bumps the tag and digest together. Pin it, or add "
                    + "it to ImagePinsTests.Unpinned with why a digest would pin nothing"
            );
    }

    [Test]
    public async Task Every_Dockerfile_folder_has_a_Dependabot_docker_entry()
    {
        var config = await File.ReadAllTextAsync(MonorepoRoot.Combine(".github", "dependabot.yml"))
            .ConfigureAwait(false);
        var covered = DockerEntry
            .Matches(config.ReplaceLineEndings("\n"))
            .Select(m => m.Groups["dir"].Value.Trim('/'))
            .ToHashSet(StringComparer.Ordinal);

        Files(IsImageFile)
            .Select(f => Relative(Path.GetDirectoryName(f) ?? ""))
            .Where(dir => !covered.Contains(dir))
            .Should()
            .BeEmpty(
                "a digest pin Dependabot does not read never moves again; add a package-ecosystem \"docker\" entry "
                    + "for the folder to .github/dependabot.yml"
            );
    }

    [Test]
    public async Task Every_compose_Postgres_and_RabbitMQ_is_the_one_CI_runs()
    {
        var pins = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var line in await File.ReadAllLinesAsync(
                    MonorepoRoot.Combine(".github", "ci", "services", "Dockerfile")
                )
                .ConfigureAwait(false)
        )
        {
            var from = From.Match(line);
            if (from.Success)
                pins[ImageName(from.Groups["image"].Value)] = from.Groups["image"].Value;
        }
        pins.Keys.Should().BeEquivalentTo(["postgres", "rabbitmq"]);

        var drifted = new List<string>();
        var seen = 0;
        foreach (
            var file in Files(name =>
                name.Contains("compose", StringComparison.OrdinalIgnoreCase)
                && (
                    name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
                )
            )
        )
        {
            if (ComposeNeverRun.ContainsKey(Relative(file)))
                continue;
            foreach (var line in await File.ReadAllLinesAsync(file).ConfigureAwait(false))
            {
                var image = ComposeImage.Match(line);
                if (
                    !image.Success
                    || !pins.TryGetValue(ImageName(image.Groups["image"].Value), out var pin)
                )
                    continue;
                seen++;
                if (!string.Equals(image.Groups["image"].Value, pin, StringComparison.Ordinal))
                    drifted.Add($"{Relative(file)}: {image.Groups["image"].Value}, CI runs {pin}");
            }
        }

        seen.Should().BePositive("the compose files run Postgres");
        drifted
            .Should()
            .BeEmpty(
                "a local stack runs the Postgres and RabbitMQ CI runs, which .github/ci/services/Dockerfile pins; "
                    + "copy its reference into the compose file"
            );
    }

    /// <summary>A file an image is built from: <c>Dockerfile</c>, <c>Containerfile</c> (podman's name) or <c>*.Dockerfile</c>.</summary>
    private static bool IsImageFile(string name) =>
        string.Equals(name, "Dockerfile", StringComparison.Ordinal)
        || string.Equals(name, "Containerfile", StringComparison.Ordinal)
        || name.EndsWith(".Dockerfile", StringComparison.Ordinal);

    private static IEnumerable<string> Files(Func<string, bool> named)
    {
        var pending = new Stack<string>([MonorepoRoot.Path]);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (!Skipped.Contains(Path.GetFileName(sub)))
                    pending.Push(sub);
            foreach (var file in Directory.EnumerateFiles(dir))
                if (named(Path.GetFileName(file)))
                    yield return file;
        }
    }

    private static string Relative(string path) =>
        Path.GetRelativePath(MonorepoRoot.Path, path).Replace('\\', '/');

    /// <summary>The image without its digest and tag: <c>docker.io/rancher/k3s</c>.</summary>
    private static string WithoutTag(string image)
    {
        var name = image.Split('@')[0];
        var slash = name.LastIndexOf('/');
        var colon = name.LastIndexOf(':');
        return colon > slash ? name[..colon] : name;
    }

    /// <summary>The image's last path segment without tag or digest: <c>postgres</c>, <c>rabbitmq</c>.</summary>
    private static string ImageName(string image)
    {
        var name = WithoutTag(image);
        return name[(name.LastIndexOf('/') + 1)..];
    }

    [GeneratedRegex(
        @"^\s*FROM\s+(--\S+\s+)*(?<image>\S+)(\s+AS\s+(?<stage>\S+))?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex From { get; }

    [GeneratedRegex(
        @"^\S+@sha256:[0-9a-f]{64}$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex Digest { get; }

    [GeneratedRegex(
        @"^\s*image:\s*[""']?(?<image>[^\s""'#]+)",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex ComposeImage { get; }

    [GeneratedRegex(
        @"package-ecosystem:\s*""docker""\s*\n\s*directory:\s*""(?<dir>[^""]+)""",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 5_000
    )]
    private static partial Regex DockerEntry { get; }
}
