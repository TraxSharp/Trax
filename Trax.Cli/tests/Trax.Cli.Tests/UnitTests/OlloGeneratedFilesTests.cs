using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Trax.Cli.Clients;
using Trax.Cli.Generator.Contracts;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The Ollo files <c>Trax.Samples.ContractSchema.E2E</c> commits are what the generators write today from the
/// committed <c>ollo-context.graphql</c> and <c>ops/*.graphql</c>: the client <c>trax client --schema</c> writes, and
/// the registration, models and trains <c>trax generate --contract --path /ollo/graphql</c> writes. A change to either
/// generator that changes them fails here until they are generated again. The junctions are the sample's own answers,
/// so they are not compared, nor is the authorization of a train class; the contract's files are committed after
/// CSharpier, so they are compared by their C# with its whitespace normalised.
/// </summary>
public class OlloGeneratedFilesTests
{
    private const string Project = "Trax.Samples.ContractSchema.E2E.Ollo";

    [Test]
    public async Task The_committed_ollo_client_is_what_trax_client_generates()
    {
        var ollo = OlloDirectory();
        var documents = new List<ClientDocumentFile>();
        foreach (
            var path in Directory
                .GetFiles(Path.Combine(ollo, "ops"), "*.graphql")
                .Order(StringComparer.Ordinal)
        )
            documents.Add(
                new ClientDocumentFile(
                    "ops/" + Path.GetFileName(path),
                    await File.ReadAllTextAsync(path).ConfigureAwait(false)
                )
            );
        var options = new SchemaClientOptions(
            await File.ReadAllTextAsync(Path.Combine(ollo, "ollo-context.graphql"))
                .ConfigureAwait(false),
            documents,
            "Ollo"
        );

        var drift = await ClientGenerator
            .CheckSchemaCSharpAsync(options, Project + ".Client", Path.Combine(ollo, "Client"))
            .ConfigureAwait(false);

        drift.Should().BeEmpty("the client is regenerated with trax client --schema");
    }

    [Test]
    public async Task The_committed_ollo_contract_files_are_what_trax_generate_writes()
    {
        var ollo = OlloDirectory();
        var contract = await ContractSchema
            .ReadAsync(Path.Combine(ollo, "ollo-context.graphql"))
            .ConfigureAwait(false);
        var writer = new ContractWriter(contract, Project, "/ollo/graphql");
        List<(string Path, string Text)> expected = writer
            .TrainsFiles()
            .Where(f => !f.Path.Contains("/Junctions/", StringComparison.Ordinal))
            .Select(f => (Path: "Trains/" + f.Path, f.Text))
            .Append((writer.RegistrationFile, writer.Registration(Project)))
            .ToList();
        var committed = Directory
            .GetFiles(ollo, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(ollo, f).Replace('\\', '/'))
            .Where(f =>
                (
                    f.StartsWith("Trains/", StringComparison.Ordinal)
                    && !f.Contains("/Junctions/", StringComparison.Ordinal)
                ) || string.Equals(f, writer.RegistrationFile, StringComparison.Ordinal)
            )
            .Order(StringComparer.Ordinal);

        committed
            .Should()
            .Equal(
                expected.Select(f => f.Path).Order(StringComparer.Ordinal),
                "every generated file but a junction is committed, and nothing else"
            );
        var differ = new List<string>();
        foreach (var (path, text) in expected)
            if (
                !string.Equals(
                    Normalised(
                        path,
                        await File.ReadAllTextAsync(Path.Combine(ollo, path)).ConfigureAwait(false)
                    ),
                    Normalised(path, text),
                    StringComparison.Ordinal
                )
            )
                differ.Add(path);

        differ.Should().BeEmpty("each is what trax generate --contract writes");
    }

    // The C# with its whitespace normalised, so a file CSharpier formatted compares with the generator's text. A
    // train class is its tokens without its attributes or comments: the generator asks you to decide who may call it
    // (Ollo's server field is [TraxAllowAnonymous]), so only its shape is the generator's.
    private static string Normalised(string path, string csharp)
    {
        var root = SyntaxFactory.ParseCompilationUnit(csharp);
        var file = Path.GetFileName(path);
        if (!file.EndsWith("Train.cs", StringComparison.Ordinal) || file.StartsWith('I'))
            return root.NormalizeWhitespace().ToFullString();
        return string.Join(
            ' ',
            root.DescendantTokens()
                .Where(t =>
                    t.Parent is not { } parent
                    || !parent.AncestorsAndSelf().OfType<AttributeListSyntax>().Any()
                )
                .Select(t => t.Text)
        );
    }

    private static string OlloDirectory()
    {
        for (
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            dir is not null;
            dir = dir.Parent
        )
        {
            var ollo = Path.Combine(
                dir.FullName,
                "Trax.Samples",
                "tests",
                "Trax.Samples.ContractSchema.E2E",
                "Ollo"
            );
            if (File.Exists(Path.Combine(dir.FullName, "global.json")) && Directory.Exists(ollo))
                return ollo;
        }
        throw new InvalidOperationException(
            "No Trax.Samples Ollo directory above the test directory."
        );
    }
}
