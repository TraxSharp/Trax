using Trax.Core.Extensions;

namespace Trax.Scheduler.Tests.Meta.Infrastructure;

/// <summary>
/// Finds the projects under the folder's <c>src</c> that reference a client for infrastructure a
/// deployment must provide, and whether each contains a <c>DeployFact.Add</c>.
/// </summary>
internal static partial class DeployFactScan
{
    /// <summary>
    /// The package references that mean a project connects to infrastructure: RabbitMQ, SQS,
    /// Lambda, and Npgsql in any of its packages.
    /// </summary>
    [GeneratedRegex(
        @"<PackageReference\s+Include=""(RabbitMQ\.Client|AWSSDK\.SQS|AWSSDK\.Lambda|Npgsql[^""]*)""",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex InfrastructureClient { get; }

    [GeneratedRegex(@"\bDeployFact\.Add\s*\(", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RecordsAFact { get; }

    /// <summary>
    /// Every project under <c>src</c> that references an infrastructure client, by name, and
    /// whether it records a deploy fact.
    /// </summary>
    public static async Task<Dictionary<string, bool>> ClientsAsync()
    {
        var clients = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var project in SourceFiles.Projects("src"))
        {
            var csproj = await File.ReadAllTextAsync(project).ConfigureAwait(false);
            if (!InfrastructureClient.IsMatch(csproj))
                continue;
            clients[Path.GetFileNameWithoutExtension(project)] = await RecordsAsync(
                    Path.GetDirectoryName(project).NotNull()
                )
                .ConfigureAwait(false);
        }
        return clients;
    }

    private static async Task<bool> RecordsAsync(string projectDirectory)
    {
        foreach (var file in SourceFiles.CSharp(RepoRoot.Relative(projectDirectory)))
        {
            var text = SourceText.StripCommentsAndStrings(
                await File.ReadAllTextAsync(file).ConfigureAwait(false)
            );
            if (RecordsAFact.IsMatch(text))
                return true;
        }
        return false;
    }
}
