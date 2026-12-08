using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Trax.Core.Extensions;
using static Trax.Samples.Templates.Tests.Utils.Dotnet;

namespace Trax.Samples.Templates.Tests.Utils;

/// <summary>
/// The packages a scaffold restores: the template package and every Trax package it pins, packed
/// from this repository at one throwaway version, in a folder feed a scaffold's
/// <c>nuget.config</c> points at.
///
/// <para>
/// A packed template pins every Trax package at the version it was packed with
/// (Trax.Docs/adr/0042-trax-is-one-repository-and-releases-at-one-version.md), so a scaffold
/// can only restore if those exact packages exist. Packing them here tests the templates against
/// the code in the same commit, which is also what the release ships. The version is new on every
/// run, so the global packages folder never serves a stale build under it.
/// </para>
///
/// <para>
/// The Trax packages are built under their own configuration, <c>ScaffoldTest</c>, so packing
/// them at another version does not rebuild the outputs the rest of the run is testing.
/// </para>
/// </summary>
internal static class ScaffoldFeed
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Packed? _packed;

    public sealed record Packed(string Root, string Feed, string TemplatesNupkg, string Version);

    /// <summary>Packs everything once per test run and returns where it is.</summary>
    public static async Task<Packed> Get()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return _packed ??= await Pack().ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Writes a <c>nuget.config</c> into <paramref name="directory"/> that resolves Trax packages
    /// from the feed and everything else from the packages this repository's own restore already
    /// downloaded: the global packages folder and any fallback folders. A scaffold pins the same
    /// third-party versions the template projects restore here
    /// (docs/adr/0004-the-template-package-carries-its-package-versions.md), so it needs nothing
    /// else, and a test downloads nothing while it runs: trax-test runs it with no network. A
    /// scaffold that asks for a package the repository does not restore fails here, on CI too,
    /// instead of quietly fetching it.
    /// </summary>
    public static async Task WriteNuGetConfig(string directory, Packed packed)
    {
        var restored = (await RestoredPackageFolders(directory).ConfigureAwait(false))
            .Select(
                (folder, i) =>
                    (Key: "restored-" + i.ToString(CultureInfo.InvariantCulture), Folder: folder)
            )
            .ToList();
        var config = new XDocument(
            new XElement(
                "configuration",
                new XElement(
                    "packageSources",
                    new XElement("clear"),
                    Source("scaffold", packed.Feed),
                    restored.Select(r => Source(r.Key, r.Folder))
                ),
                new XElement(
                    "packageSourceMapping",
                    new XElement("clear"),
                    Mapping("scaffold", "Trax.*"),
                    restored.Select(r => Mapping(r.Key, "*"))
                )
            )
        );
        await File.WriteAllTextAsync(Path.Combine(directory, "nuget.config"), config.ToString())
            .ConfigureAwait(false);

        static XElement Source(string key, string folder) =>
            new("add", new XAttribute("key", key), new XAttribute("value", folder));

        static XElement Mapping(string key, string pattern) =>
            new(
                "packageSource",
                new XAttribute("key", key),
                new XElement("package", new XAttribute("pattern", pattern))
            );
    }

    /// <summary>
    /// The global packages folder as NuGet resolves it in <paramref name="directory"/>
    /// (<c>NUGET_PACKAGES</c>, a config's <c>globalPackagesFolder</c>, or the default).
    /// </summary>
    public static async Task<string> GlobalPackagesFolder(string directory)
    {
        var (_, output) = await Run(directory, "nuget", "locals", "global-packages", "--list")
            .ConfigureAwait(false);
        const string Prefix = "global-packages:";
        return output
            .Split('\n')
            .Select(l => l.Trim())
            .Single(l => l.StartsWith(Prefix, StringComparison.Ordinal))[Prefix.Length..]
            .Trim();
    }

    // The global packages folder, then the fallback folders NUGET_FALLBACK_PACKAGES names.
    private static async Task<List<string>> RestoredPackageFolders(string directory)
    {
        var global = await GlobalPackagesFolder(directory).ConfigureAwait(false);
        var fallback = (Environment.GetEnvironmentVariable("NUGET_FALLBACK_PACKAGES") ?? "").Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        return new[] { global }
            .Concat(fallback)
            .Where(Directory.Exists)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Deletes the feed, and the packages a run restored into the global packages folder under
    /// its throwaway version, which nothing will ask for again.
    /// </summary>
    public static void Delete()
    {
        if (_packed is null)
            return;

        if (Directory.Exists(_packed.Root))
            Directory.Delete(_packed.Root, recursive: true);

        var globalPackages =
            Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget",
                "packages"
            );
        if (!Directory.Exists(globalPackages))
            return;
        foreach (var package in Directory.EnumerateDirectories(globalPackages, "trax.*"))
        {
            var restored = Path.Combine(package, _packed.Version.ToLowerInvariant());
            if (Directory.Exists(restored))
                Directory.Delete(restored, recursive: true);
        }
    }

    private static async Task<Packed> Pack()
    {
        var version = string.Create(
            CultureInfo.InvariantCulture,
            $"0.0.0-scaffold.{TimeProvider.System.GetUtcNow().UtcDateTime:yyyyMMddHHmmss}"
        );
        var root = Path.Combine(Path.GetTempPath(), "trax-scaffold-feed-" + Guid.NewGuid());
        var feed = Path.Combine(root, "feed");
        Directory.CreateDirectory(feed);
        try
        {
            return await PackInto(root, feed, version).ConfigureAwait(false);
        }
        catch
        {
            // Delete() only knows about a feed that finished packing.
            Directory.Delete(root, recursive: true);
            throw;
        }
    }

    private static async Task<Packed> PackInto(string root, string feed, string version)
    {
        var templatesProject = Path.Combine(
            RepoRoot(),
            "templates",
            "Trax.Samples.Templates.csproj"
        );
        await Run(root, "pack", templatesProject, "--output", root, $"-p:Version={version}")
            .ConfigureAwait(false);
        var templatesNupkg = Directory.GetFiles(root, "*.nupkg").Single();

        // The Trax packages the templates pin are exactly the ones a scaffold can resolve. Each
        // is in the restore graph of the template projects, so it is already restored, except
        // Trax.Analyzers: the strict option's package, whose project the repository's own build
        // never references. It is restored here, from its lockfile.
        var projects = (await PinnedTraxPackagesAsync(templatesNupkg).ConfigureAwait(false))
            .Select(id => TraxProject(id))
            .ToList();
        foreach (
            var project in projects.Where(p =>
                !File.Exists(
                    Path.Combine(Path.GetDirectoryName(p).NotNull(), "obj", "project.assets.json")
                )
            )
        )
            await Run(root, "restore", project, "--locked-mode").ConfigureAwait(false);

        var traversal = Path.Combine(root, "pack-trax.proj");
        await File.WriteAllTextAsync(traversal, PackTraxProject(projects, feed, version))
            .ConfigureAwait(false);
        await Run(
                root,
                "msbuild",
                traversal,
                "-t:PackTrax",
                "-m",
                "-nodeReuse:false",
                "-nologo",
                "-v:minimal"
            )
            .ConfigureAwait(false);

        return new Packed(root, feed, templatesNupkg, version);
    }

    // A traversal project that packs every Trax project into the feed at the given version.
    private static string PackTraxProject(List<string> projects, string feed, string version) =>
        new XDocument(
            new XElement(
                "Project",
                new XElement(
                    "ItemGroup",
                    projects.Select(p => new XElement("TraxPackage", new XAttribute("Include", p)))
                ),
                new XElement(
                    "Target",
                    new XAttribute("Name", "PackTrax"),
                    new XElement(
                        "MSBuild",
                        new XAttribute("Projects", "@(TraxPackage)"),
                        new XAttribute("Targets", "Pack"),
                        new XAttribute("BuildInParallel", "true"),
                        new XAttribute(
                            "Properties",
                            $"Configuration=ScaffoldTest;Version={version};"
                                + $"PackageOutputPath={feed};EnablePackageValidation=false"
                        )
                    )
                )
            )
        ).ToString();

    /// <summary>
    /// The Trax package ids the packed templates pin, read from each template's
    /// Directory.Packages.props inside the package just packed.
    /// </summary>
    private static async Task<List<string>> PinnedTraxPackagesAsync(string templatesNupkg)
    {
        var zip = await ZipFile.OpenReadAsync(templatesNupkg).ConfigureAwait(false);
        await using (zip.ConfigureAwait(false))
        {
            var pins = new List<XElement>();
            foreach (
                var entry in zip.Entries.Where(e =>
                    string.Equals(e.Name, "Directory.Packages.props", StringComparison.Ordinal)
                )
            )
            {
                var stream = await entry.OpenAsync().ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                    pins.AddRange(
                        (
                            await XDocument
                                .LoadAsync(stream, LoadOptions.None, CancellationToken.None)
                                .ConfigureAwait(false)
                        ).Descendants("PackageVersion")
                    );
            }
            return pins.Select(e => e.Attribute("Include").NotNull().Value)
                .Where(id => id.StartsWith("Trax.", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
    }

    // A package is the csproj of its name, unless a project names it with <PackageId>: Trax.Analyzers
    // is packed by Trax.Analyzers.Package, beside the Trax.Analyzers project that holds the rules.
    private static string TraxProject(string id)
    {
        var monorepo = Path.GetDirectoryName(RepoRoot()).NotNull();
        var sources = Directory
            .EnumerateDirectories(monorepo, "Trax.*")
            .SelectMany(f => new[] { Path.Combine(f, "src"), Path.Combine(f, "dotnet", "src") })
            .Where(Directory.Exists)
            .ToList();
        var named = sources
            .SelectMany(src =>
                Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories)
            )
            .Where(csproj =>
                XDocument
                    .Load(csproj)
                    .Descendants("PackageId")
                    .Any(e => string.Equals(e.Value.Trim(), id, StringComparison.Ordinal))
            )
            .ToList();
        if (named.Count == 1)
            return named[0];
        return sources
                .Select(src => Path.Combine(src, id, id + ".csproj"))
                .SingleOrDefault(File.Exists)
            ?? throw new InvalidOperationException(
                $"The templates pin {id}, but no project in the repository packs it."
            );
    }
}
