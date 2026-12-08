using System.Reflection;
using Trax.Core.Extensions;
using static Trax.Samples.Templates.Tests.Utils.Dotnet;

namespace Trax.Samples.Templates.Tests.Utils;

/// <summary>
/// The template package <see cref="ScaffoldFeed"/> packed from this commit, installed for the trax tool built beside
/// these tests, so a test can run <c>trax generate</c>, whose hub step is a plain <c>dotnet new trax-hub</c>,
/// without the template being installed on the machine and without touching the machine's templates.
///
/// <para>The tool and the <c>dotnet new</c> it runs take their templates from <c>DOTNET_CLI_HOME</c>, pointed at
/// a home of this hive's own. That also moves NuGet's default global packages folder, so <c>NUGET_PACKAGES</c>
/// names the real one, where this repository's restore put every package a scaffold pins. <see cref="Root"/>
/// holds the scaffold's <c>nuget.config</c>, so a project generated under it restores the Trax packages from the
/// feed.</para>
/// </summary>
internal sealed class TemplateHive : IDisposable
{
    private readonly Dictionary<string, string> _environment;

    private TemplateHive(string root, Dictionary<string, string> environment)
    {
        Root = root;
        _environment = environment;
    }

    public string Root { get; }

    public static async Task<TemplateHive> InstallAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"trax-cli-hive-{Guid.NewGuid():N}");
        var home = Path.Combine(root, "home");
        Directory.CreateDirectory(home);

        var packed = await ScaffoldFeed.Get().ConfigureAwait(false);
        await ScaffoldFeed.WriteNuGetConfig(root, packed).ConfigureAwait(false);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DOTNET_CLI_HOME"] = home,
            ["NUGET_PACKAGES"] = await ScaffoldFeed
                .GlobalPackagesFolder(root)
                .ConfigureAwait(false),
            ["DOTNET_NOLOGO"] = "1",
        };
        await Run(root, environment, allowFailure: false, "new", "install", packed.TemplatesNupkg)
            .ConfigureAwait(false);
        return new TemplateHive(root, environment);
    }

    /// <summary>Runs the trax tool with this hive's templates, and answers its exit code and output.</summary>
    public Task<(int ExitCode, string Output)> TraxAsync(
        string workingDirectory,
        params string[] args
    ) => Run(workingDirectory, _environment, allowFailure: true, [Tool(), .. args]);

    /// <summary>Runs dotnet with this hive's environment.</summary>
    public Task<(int ExitCode, string Output)> DotnetAsync(
        string workingDirectory,
        params string[] args
    ) => Run(workingDirectory, _environment, allowFailure: true, args);

    public void Dispose()
    {
        if (Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
    }

    // trax.dll as the project reference built it (Trax.Samples.Templates.Tests.csproj, AddTraxToolPath).
    private static string Tool() =>
        typeof(TemplateHive)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => string.Equals(a.Key, "TraxTool", StringComparison.Ordinal))
            .Value.NotNull();
}
