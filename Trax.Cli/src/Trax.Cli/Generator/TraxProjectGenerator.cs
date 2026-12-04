using System.Diagnostics;
using System.Globalization;
using Trax.Cli.Machines;
using Trax.Cli.Models;
using Trax.Core.Extensions;

namespace Trax.Cli.Generator;

public partial class TraxProjectGenerator
{
    private readonly CodeRenderer _renderer = new();
    private readonly Func<string, string, Task> _scaffoldHub;

    public TraxProjectGenerator()
        : this(RunDotnetNewAsync) { }

    /// <summary>Takes the step that scaffolds the hub (name, directory), so a test can make it fail.</summary>
    internal TraxProjectGenerator(Func<string, string, Task> scaffoldHub) =>
        _scaffoldHub = scaffoldHub;

    public async Task GenerateAsync(
        ApiSchema schema,
        string outputDir,
        string projectName,
        bool force
    )
    {
        schema = WithoutSubscriptions(schema);
        // Before the output directory is touched, so a refused schema deletes nothing.
        SchemaNames.Validate(schema, projectName);
        await StagedAsync(
                outputDir,
                force,
                staging => GenerateIntoAsync(schema, staging, projectName)
            )
            .ConfigureAwait(false);
    }

    // Builds the project in a sibling directory with `generate` and swaps it in for outputDir.
    private static async Task StagedAsync(string outputDir, bool force, Func<string, Task> generate)
    {
        outputDir = Path.GetFullPath(outputDir);
        var replacing = Directory.Exists(outputDir);
        if (replacing)
        {
            if (!force)
                throw new InvalidOperationException(
                    $"Output directory already exists: {outputDir}. Use --force to overwrite."
                );
            EnsureReplaceable(outputDir, Directory.GetCurrentDirectory());
        }

        // Build the project in a sibling directory and swap it in only when every step has succeeded, so a
        // failure (most often `dotnet new`) leaves the existing directory as it was. A sibling keeps the swap
        // a rename on one volume.
        var parent = Path.GetDirectoryName(outputDir).NotNull();
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(
            parent,
            $".{Path.GetFileName(outputDir)}.trax-generate-{Guid.NewGuid():N}"
        );
        try
        {
            Directory.CreateDirectory(staging);
            await generate(staging).ConfigureAwait(false);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }

        if (!replacing)
        {
            Directory.Move(staging, outputDir);
            return;
        }

        var previous = Path.Combine(
            parent,
            $".{Path.GetFileName(outputDir)}.trax-previous-{Guid.NewGuid():N}"
        );
        Directory.Move(outputDir, previous);
        try
        {
            Directory.Move(staging, outputDir);
        }
        catch
        {
            Directory.Move(previous, outputDir);
            TryDeleteDirectory(staging);
            throw;
        }
        TryDeleteDirectory(previous);
    }

    private async Task GenerateIntoAsync(ApiSchema schema, string outputDir, string projectName)
    {
        // 1. Scaffold the hub project via dotnet new
        var hubProjectName = $"{projectName}.Hub";
        var hubDir = Path.Combine(outputDir, hubProjectName);
        await _scaffoldHub(hubProjectName, hubDir).ConfigureAwait(false);

        // 2. Create the trains library
        var trainsProjectName = $"{projectName}.Trains";
        var trainsDir = Path.Combine(outputDir, trainsProjectName);
        await GenerateTrainsLibraryAsync(
                schema,
                trainsDir,
                projectName,
                HubPackageVersions(hubDir, hubProjectName)
            )
            .ConfigureAwait(false);

        // 3. Add ProjectReference from hub to trains library
        await AddProjectReferenceAsync(hubDir, hubProjectName, trainsProjectName)
            .ConfigureAwait(false);

        // 4. Patch hub Program.cs to scan the trains assembly
        await PatchProgramCsAsync(hubDir, projectName).ConfigureAwait(false);
    }

    /// <summary>
    /// The schema without its subscription fields: a scaffold serves its trains on the trax schema, which has no
    /// field for one. Only a contract schema (<c>trax generate --contract</c>) serves them.
    /// </summary>
    internal static ApiSchema WithoutSubscriptions(ApiSchema schema) =>
        schema.Operations.All(o => o.Kind != OperationKind.Subscription)
            ? schema
            : new ApiSchema
            {
                SourceFile = schema.SourceFile,
                SchemaType = schema.SchemaType,
                Operations = schema
                    .Operations.Where(o => o.Kind != OperationKind.Subscription)
                    .ToList(),
                Types = schema.Types,
                Enums = schema.Enums,
            };

    /// <summary>
    /// Refuses a <c>--force</c> target that replacing would do real damage to: the current directory or one of
    /// its parents (<c>--output .</c>), and any directory holding a git repository or worktree, at any depth.
    /// </summary>
    internal static void EnsureReplaceable(string outputDir, string currentDirectory)
    {
        var target = TrimSeparators(Path.GetFullPath(outputDir));
        var current = TrimSeparators(Path.GetFullPath(currentDirectory));
        var comparison = OperatingSystem.IsLinux()
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

        if (
            string.Equals(target, current, comparison)
            || current.StartsWith(target + Path.DirectorySeparatorChar, comparison)
            || string.Equals(
                Path.GetPathRoot(target),
                target + Path.DirectorySeparatorChar,
                StringComparison.Ordinal
            )
            || string.Equals(Path.GetPathRoot(target), target, StringComparison.Ordinal)
        )
            throw new InvalidOperationException(
                $"Refusing to replace {outputDir}: it is the current directory or one of its parents. "
                    + "Choose a new output directory."
            );

        if (ContainsGitRepository(target))
            throw new InvalidOperationException(
                $"Refusing to replace {outputDir}: it holds a git repository (.git) at some depth. "
                    + "Choose a new output directory."
            );
    }

    // A .git directory or a worktree's .git file, in the target itself or anywhere below it. Dot-files carry the
    // Hidden attribute on Unix, which the default enumeration skips, so nothing is skipped except symlinks: they
    // are not followed, and deleting the directory removes a link, not what it points at.
    private static bool ContainsGitRepository(string target) =>
        Directory
            .EnumerateFileSystemEntries(
                target,
                ".git",
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    MatchCasing = MatchCasing.CaseSensitive,
                }
            )
            .Any();

    private static string TrimSeparators(string path) =>
        path.Length > 1
            ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : path;

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a leftover staging directory is visible, named, and harmless.
        }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The version the hub resolves each Trax package the trains library references at: the pins the template
    /// ships in the hub's <c>Directory.Packages.props</c>, else a <c>Version</c> on the hub's own
    /// <c>PackageReference</c>. The trains library sits beside the hub, outside that file's reach, so it gets
    /// the same versions written into its csproj; a float there would let the pair resolve different Trax
    /// releases. A hub that pins none of them is refused rather than floated.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> HubPackageVersions(
        string hubDir,
        string hubProjectName
    )
    {
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        ReadVersions(Path.Combine(hubDir, "Directory.Packages.props"), "PackageVersion", versions);
        ReadVersions(
            Path.Combine(hubDir, $"{hubProjectName}.csproj"),
            "PackageReference",
            versions
        );

        var missing = CodeRenderer.TrainsPackages.Where(p => !versions.ContainsKey(p)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"The hub scaffolded at {hubDir} pins no version for {string.Join(", ", missing)}, so the "
                    + "trains library cannot reference the same Trax release. The installed trax-hub template "
                    + "does not match this version of trax: run dotnet new install Trax.Samples.Templates."
            );
        // The version is written into the trains csproj as an attribute value, so anything that is not a
        // NuGet version or range (a quote, say) would break that file or add to it.
        var malformed = CodeRenderer
            .TrainsPackages.Where(p => !IsNuGetVersion(versions[p]))
            .ToList();
        if (malformed.Count > 0)
            throw new InvalidOperationException(
                $"The hub scaffolded at {hubDir} pins "
                    + string.Join(", ", malformed.Select(p => $"{p} at '{versions[p]}'"))
                    + ", which is not a NuGet version or version range, so it cannot be written into the "
                    + "trains library's csproj. Fix the pin in the hub."
            );
        return CodeRenderer.TrainsPackages.ToDictionary(
            p => p,
            p => versions[p],
            StringComparer.Ordinal
        );
    }

    /// <summary>A NuGet version (<c>1.2.3</c>, <c>1.2.3-beta.1</c>, a float such as <c>1.*</c>) or a range (<c>[1.0,2.0)</c>).</summary>
    internal static bool IsNuGetVersion(string version) => NuGetVersion.IsMatch(version.Trim());

    private const string VersionPattern =
        @"(\*|\d+(\.(\d+|\*)){0,3}(-[0-9A-Za-z.*-]+)?(\+[0-9A-Za-z.-]+)?)";

    [System.Text.RegularExpressions.GeneratedRegex(
        "^("
            + VersionPattern
            + @"|[\[(]\s*"
            + VersionPattern
            + @"?\s*(,\s*"
            + VersionPattern
            + @"?\s*)?[\])])\z",
        System.Text.RegularExpressions.RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial System.Text.RegularExpressions.Regex NuGetVersion { get; }

    private static void ReadVersions(
        string path,
        string element,
        Dictionary<string, string> versions
    )
    {
        if (!File.Exists(path))
            return;
        System.Xml.Linq.XDocument document;
        try
        {
            document = System.Xml.Linq.XDocument.Load(path);
        }
        catch (Exception ex)
            when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Cannot read {path}: {ex.Message}", ex);
        }
        foreach (
            var item in document
                .Descendants()
                .Where(e => string.Equals(e.Name.LocalName, element, StringComparison.Ordinal))
        )
        {
            var include = (string?)item.Attribute("Include");
            var version = (string?)item.Attribute("Version");
            if (!string.IsNullOrWhiteSpace(include) && !string.IsNullOrWhiteSpace(version))
                versions.TryAdd(include, version);
        }
    }

    internal async Task GenerateTrainsLibraryAsync(
        ApiSchema schema,
        string trainsDir,
        string projectName,
        IReadOnlyDictionary<string, string>? packageVersions = null
    )
    {
        schema = WithoutSubscriptions(schema);
        SchemaNames.Validate(schema, projectName);

        var trainsProjectName = $"{projectName}.Trains";
        Directory.CreateDirectory(trainsDir);

        // If the schema has shared types or enums, set the models namespace
        // so generated code includes the correct using directive
        var hasSharedTypes =
            schema.Types.Any(t => !t.IsBuiltIn && t.Fields.Count > 0) || schema.Enums.Count > 0;
        if (hasSharedTypes)
        {
            _renderer.SetModelsNamespace($"{projectName}.Trains.Models");
            _renderer.SetModelNames(
                schema
                    .Types.Where(t => !t.IsBuiltIn && t.Fields.Count > 0)
                    .Select(t => t.Name)
                    .Concat(schema.Enums.Select(e => e.Name))
            );
        }

        // Write trains csproj
        await WriteFileAsync(
                Path.Combine(trainsDir, $"{trainsProjectName}.csproj"),
                await (
                    packageVersions is null
                        ? _renderer.RenderTrainsCsprojAsync()
                        : _renderer.RenderTrainsCsprojAsync(packageVersions)
                ).ConfigureAwait(false)
            )
            .ConfigureAwait(false);

        // Write ManifestNames.cs
        await WriteFileAsync(
                Path.Combine(trainsDir, "ManifestNames.cs"),
                await _renderer
                    .RenderManifestNamesAsync(schema.Operations, projectName)
                    .ConfigureAwait(false)
            )
            .ConfigureAwait(false);

        // Write GraphQLNamespaces.cs
        await WriteGraphQLNamespacesAsync(schema, trainsDir, projectName).ConfigureAwait(false);

        await WriteModelsAsync(schema, trainsDir, projectName).ConfigureAwait(false);

        // Write trains
        foreach (var operation in schema.Operations)
            await WriteTrainAsync(operation, trainsDir, projectName).ConfigureAwait(false);
    }

    private async Task WriteGraphQLNamespacesAsync(
        ApiSchema schema,
        string trainsDir,
        string projectName
    )
    {
        var groups = schema
            .Operations.Select(o => o.Group)
            .Where(g => g != null)
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        if (groups.Count > 0)
        {
            await WriteFileAsync(
                    Path.Combine(trainsDir, "GraphQLNamespaces.cs"),
                    await _renderer
                        .RenderGraphQLNamespacesAsync(groups, projectName)
                        .ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    private async Task WriteModelsAsync(ApiSchema schema, string trainsDir, string projectName)
    {
        // Write shared types in Models/
        foreach (var apiType in schema.Types)
        {
            if (apiType.IsBuiltIn || apiType.Fields.Count == 0)
                continue;

            var modelsDir = Path.Combine(trainsDir, "Models");
            Directory.CreateDirectory(modelsDir);
            await WriteFileAsync(
                    Path.Combine(modelsDir, $"{apiType.Name}.cs"),
                    await _renderer
                        .RenderTypeRecordAsync(apiType, projectName, group: null)
                        .ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }

        // Write enums in Models/
        foreach (var apiEnum in schema.Enums)
        {
            var modelsDir = Path.Combine(trainsDir, "Models");
            Directory.CreateDirectory(modelsDir);
            await WriteFileAsync(
                    Path.Combine(modelsDir, $"{apiEnum.Name}.cs"),
                    await _renderer.RenderEnumAsync(apiEnum, projectName).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }
    }

    private async Task WriteTrainAsync(ApiOperation operation, string trainsDir, string projectName)
    {
        var group = operation.Group ?? "General";
        var trainDir = Path.Combine(trainsDir, "Trains", group, operation.Name);
        var junctionDir = Path.Combine(trainDir, "Junctions");
        Directory.CreateDirectory(junctionDir);

        await WriteFileAsync(
                Path.Combine(trainDir, $"I{operation.Name}Train.cs"),
                await _renderer
                    .RenderTrainInterfaceAsync(operation, projectName)
                    .ConfigureAwait(false)
            )
            .ConfigureAwait(false);

        await WriteFileAsync(
                Path.Combine(trainDir, $"{operation.Name}Train.cs"),
                await _renderer
                    .RenderTrainImplementationAsync(operation, projectName)
                    .ConfigureAwait(false)
            )
            .ConfigureAwait(false);

        await WriteFileAsync(
                Path.Combine(trainDir, $"{operation.InputType.Name}.cs"),
                await _renderer.RenderInputAsync(operation, projectName).ConfigureAwait(false)
            )
            .ConfigureAwait(false);

        if (!operation.OutputType.IsBuiltIn && operation.OutputType.Fields.Count > 0)
        {
            await WriteFileAsync(
                    Path.Combine(trainDir, $"{operation.OutputType.Name}.cs"),
                    await _renderer.RenderOutputAsync(operation, projectName).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
        }

        await WriteFileAsync(
                Path.Combine(junctionDir, $"{operation.Name}Junction.cs"),
                await _renderer.RenderJunctionAsync(operation, projectName).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
    }

    internal static async Task AddProjectReferenceAsync(
        string apiDir,
        string apiProjectName,
        string trainsProjectName
    )
    {
        var csprojPath = Path.Combine(apiDir, $"{apiProjectName}.csproj");
        var content = await File.ReadAllTextAsync(csprojPath).ConfigureAwait(false);

        content = content.Replace(
            "</Project>",
            $"""

              <ItemGroup>
                <ProjectReference Include="..\{trainsProjectName}\{trainsProjectName}.csproj" />
              </ItemGroup>
            </Project>
            """,
            StringComparison.Ordinal
        );

        await File.WriteAllTextAsync(csprojPath, content).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds the trains assembly to the hub's <c>AddMediator(typeof(Program).Assembly)</c> scan. The name is
    /// written fully qualified, so no using directive is inserted: finding where one may go needs a parse, and
    /// the template's last <c>using</c> is a statement inside a block. A template that no longer has the scan
    /// is refused, since the hub would otherwise build and register none of the generated trains.
    /// </summary>
    internal static async Task PatchProgramCsAsync(string hubDir, string projectName)
    {
        const string scan = "typeof(Program).Assembly";
        var programPath = Path.Combine(hubDir, "Program.cs");
        if (!File.Exists(programPath))
            throw new InvalidOperationException(
                $"The hub template produced no Program.cs at {programPath}, so the generated trains cannot be "
                    + "registered. The installed trax-hub template does not match this version of trax."
            );

        var content = await File.ReadAllTextAsync(programPath).ConfigureAwait(false);
        if (!content.Contains(scan, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"The hub's Program.cs ({programPath}) has no '{scan}' to add the trains assembly to, so the "
                    + "generated trains would not be registered. The installed trax-hub template does not match "
                    + "this version of trax."
            );

        content = content.Replace(
            scan,
            $"{scan}, typeof({projectName}.Trains.ManifestNames).Assembly",
            StringComparison.Ordinal
        );

        await File.WriteAllTextAsync(programPath, content).ConfigureAwait(false);
    }

    private static async Task RunDotnetNewAsync(string name, string outputDir)
    {
        var (exitCode, _, stderr) = await ChildProcess
            .RunAsync(
                new ProcessStartInfo
                {
                    FileName =
                        Dotnet()
                        ?? throw new InvalidOperationException(
                            "'dotnet' was not found on PATH. Install the .NET SDK."
                        ),
                    ArgumentList = { "new", "trax-hub", "-n", name, "-o", outputDir },
                    UseShellExecute = false,
                }
            )
            .ConfigureAwait(false);

        if (exitCode != 0)
            throw new InvalidOperationException(DotnetNewFailure(exitCode, stderr));
    }

    /// <summary>The message for a failed <c>dotnet new trax-hub</c>.</summary>
    internal static string DotnetNewFailure(int exitCode, string stderr) =>
        stderr.Contains("No templates or subcommands found", StringComparison.Ordinal)
            ? "The 'trax-hub' template is not installed. Run: dotnet new install Trax.Samples.Templates"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"dotnet new failed (exit code {exitCode}): {stderr}"
            );

    /// <summary>
    /// The full path of the <c>dotnet</c> to run, or null when there is none. <c>DOTNET_HOST_PATH</c>, which
    /// the .NET host sets for a tool it runs, wins when it is an absolute path to a file; otherwise <c>dotnet</c>
    /// is looked up in the absolute <c>PATH</c> entries by <see cref="ExecutableLookup"/>. A bare name is never
    /// handed to <see cref="Process"/>, which would look in the current directory first, and <c>trax generate</c>
    /// runs from whatever directory the operator is in.
    /// </summary>
    internal static string? Dotnet(
        Func<string, string?>? environment = null,
        Func<string, string?>? resolve = null,
        Func<string, bool>? isFile = null
    )
    {
        environment ??= Environment.GetEnvironmentVariable;
        isFile ??= File.Exists;
        if (
            environment("DOTNET_HOST_PATH") is { Length: > 0 } host
            && Path.IsPathFullyQualified(host)
            && isFile(host)
        )
            return host;
        return (resolve ?? ExecutableLookup.Resolve)("dotnet");
    }

    public static async Task<bool> IsDotnetAvailableAsync()
    {
        try
        {
            if (Dotnet() is not { } dotnet)
                return false;
            var psi = new ProcessStartInfo
            {
                FileName = dotnet,
                ArgumentList = { "--version" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = Process.Start(psi);
            if (process is null)
                return false;
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static async Task WriteFileAsync(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (dir != null)
            Directory.CreateDirectory(dir);

        await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
    }
}
