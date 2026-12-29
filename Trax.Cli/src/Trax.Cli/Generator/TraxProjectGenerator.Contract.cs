using System.Text.RegularExpressions;
using Trax.Cli.Generator.Contracts;

namespace Trax.Cli.Generator;

public partial class TraxProjectGenerator
{
    /// <summary>
    /// Generates a hub that serves <paramref name="contract"/> as written, at <paramref name="path"/> or else
    /// <c>/&lt;name&gt;/graphql</c>: the trains
    /// library with a train per query and mutation field and a topic train and an answering train per subscription
    /// field, the file under the hub's <c>contracts/</c>, and the <c>AddContractSchema</c> registration that maps every
    /// field and records the file's SHA-256, called from the hub's <c>AddTraxGraphQL</c>.
    /// </summary>
    internal async Task GenerateContractAsync(
        ContractSchema contract,
        string outputDir,
        string projectName,
        bool force,
        string? path = null
    )
    {
        if (!SchemaNames.IsDottedIdentifier(projectName))
            throw new InvalidOperationException(
                $"The project name '{projectName}' is not a C# namespace (dotted identifiers, such as Acme.Tracker)."
            );
        // The file's name is written into the hub's csproj, so it may hold no XML or MSBuild metacharacter.
        if (!ContractFileName.IsMatch(contract.FileName))
            throw new InvalidOperationException(
                $"The contract schema's file name '{contract.FileName}' is not letters, digits, dashes, dots and "
                    + "underscores ending in .graphql or .graphqls: rename the file (tracker.graphql)."
            );
        if (
            string.Equals(contract.Name, "trax", StringComparison.Ordinal)
            || !SchemaNames.IsIdentifier(contract.Pascal)
        )
            throw new InvalidOperationException(
                $"The contract schema's file name '{contract.FileName}' does not make a schema name: rename the "
                    + "file (tracker.graphql serves the schema tracker); trax is the host's own schema."
            );
        await StagedAsync(
                outputDir,
                force,
                staging => GenerateContractIntoAsync(contract, staging, projectName, path)
            )
            .ConfigureAwait(false);
    }

    private async Task GenerateContractIntoAsync(
        ContractSchema contract,
        string outputDir,
        string projectName,
        string? path
    )
    {
        var hubProjectName = $"{projectName}.Hub";
        var hubDir = Path.Combine(outputDir, hubProjectName);
        await _scaffoldHub(hubProjectName, hubDir).ConfigureAwait(false);

        var trainsProjectName = $"{projectName}.Trains";
        await WriteContractTrainsAsync(
                contract,
                Path.Combine(outputDir, trainsProjectName),
                projectName,
                HubPackageVersions(hubDir, hubProjectName)
            )
            .ConfigureAwait(false);

        await AddProjectReferenceAsync(hubDir, hubProjectName, trainsProjectName)
            .ConfigureAwait(false);
        await PatchProgramCsAsync(hubDir, projectName).ConfigureAwait(false);
        await WriteContractHubAsync(contract, hubDir, projectName, path).ConfigureAwait(false);
    }

    /// <summary>Writes the contract's trains library under <paramref name="trainsDir"/>.</summary>
    internal async Task WriteContractTrainsAsync(
        ContractSchema contract,
        string trainsDir,
        string projectName,
        IReadOnlyDictionary<string, string>? packageVersions = null
    )
    {
        await WriteFileAsync(
                Path.Combine(trainsDir, $"{projectName}.Trains.csproj"),
                await (
                    packageVersions is null
                        ? _renderer.RenderTrainsCsprojAsync()
                        : _renderer.RenderTrainsCsprojAsync(packageVersions)
                ).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        foreach (var file in new ContractWriter(contract, projectName).TrainsFiles())
            await WriteFileAsync(Path.Combine(trainsDir, file.Path), file.Text)
                .ConfigureAwait(false);
    }

    /// <summary>
    /// Puts the file under the hub's <c>contracts/</c>, copied to its output, writes the registration beside
    /// <c>Program.cs</c>, and calls it from the hub's <c>AddTraxGraphQL</c>.
    /// </summary>
    internal static async Task WriteContractHubAsync(
        ContractSchema contract,
        string hubDir,
        string projectName,
        string? path = null
    )
    {
        var writer = new ContractWriter(contract, projectName, path);
        var contracts = Path.Combine(hubDir, "contracts");
        Directory.CreateDirectory(contracts);
        await File.WriteAllBytesAsync(Path.Combine(contracts, contract.FileName), contract.Bytes)
            .ConfigureAwait(false);
        await WriteFileAsync(
                Path.Combine(hubDir, writer.RegistrationFile),
                writer.Registration($"{projectName}.Hub")
            )
            .ConfigureAwait(false);

        var csproj = Path.Combine(hubDir, $"{projectName}.Hub.csproj");
        var project = await File.ReadAllTextAsync(csproj).ConfigureAwait(false);
        await File.WriteAllTextAsync(
                csproj,
                project.Replace(
                    "</Project>",
                    $"""

                      <ItemGroup>
                        <None Update="contracts/{contract.FileName}" CopyToOutputDirectory="PreserveNewest" />
                      </ItemGroup>
                    </Project>
                    """,
                    StringComparison.Ordinal
                )
            )
            .ConfigureAwait(false);

        await PatchGraphQLAsync(
                Path.Combine(hubDir, "Program.cs"),
                $"global::{projectName}.Hub.{writer.RegistrationClass}.{writer.RegistrationMethod}"
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Calls <paramref name="registration"/> first in the hub's <c>AddTraxGraphQL(graphql =&gt; graphql ...)</c>. A
    /// template without that call is refused: the contract would be generated and never served.
    /// </summary>
    internal static async Task PatchGraphQLAsync(string programPath, string registration)
    {
        var content = await File.ReadAllTextAsync(programPath).ConfigureAwait(false);
        var match = GraphQLCall.Match(content);
        if (!match.Success)
            throw new InvalidOperationException(
                $"The hub's Program.cs ({programPath}) has no 'AddTraxGraphQL(graphql => graphql' to add the "
                    + "contract schema to, so it would not be served. The installed trax-hub template does not "
                    + "match this version of trax."
            );
        var parameter = match.Groups["p"].Value;
        var patched =
            content[..match.Index]
            + $"{match.Value[..^parameter.Length]}{registration}({parameter})"
            + content[(match.Index + match.Length)..];
        await File.WriteAllTextAsync(programPath, patched).ConfigureAwait(false);
    }

    [GeneratedRegex(
        @"AddTraxGraphQL\(\s*(?<p>[A-Za-z_][A-Za-z0-9_]*)\s*=>\s*\k<p>\b",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex GraphQLCall { get; }

    [GeneratedRegex(
        @"^[A-Za-z0-9_.-]+\.graphqls?$",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ContractFileName { get; }
}
