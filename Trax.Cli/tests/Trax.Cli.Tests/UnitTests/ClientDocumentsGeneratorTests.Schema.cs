using System.Globalization;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Trax.Cli.Commands;
using Trax.Cli.Tests.Fakes;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// <c>trax client --schema</c> writes a .NET client for a schema the app does not host: the documents as
/// <c>TraxDocument</c>s and a typed client interface over <c>Trax.Client</c>, a subscription as the stream of
/// <c>TraxStreamEvent</c>s that ends with why it ended.
/// </summary>
public partial class ClientDocumentsGeneratorTests
{
    private const string TrackerSchema = """
        schema { query: Query mutation: Mutation subscription: Subscription }

        type Query {
          "An item, or null when the caller may not see it."
          item(id: ID!): Item
          items(kind: ItemKind): [Item!]!
        }

        type Mutation {
          fileWork(input: FileWorkInput!): FileWorkResult!
        }

        type Subscription {
          sessionChanged(id: ID!, participant: ID!): Session!
        }

        enum ItemKind {
          ISSUE
          PULL_REQUEST
        }

        type Item {
          id: ID!
          title: String!
          kind: ItemKind!
          labels: [String!]!
        }

        input FileWorkInput {
          idempotencyKey: ID!
          title: String!
          kind: ItemKind
        }

        type FileWorkResult {
          item: Item
          problem: String
        }

        type Session {
          id: ID!
          participants: [String!]!
        }
        """;

    private static readonly (string Name, string Text)[] TrackerDocuments =
    [
        ("Item.graphql", "query Item($id: ID!) { item(id: $id) { id title kind labels } }"),
        ("Items.graphql", "query Items($kind: ItemKind) { items(kind: $kind) { id kind } }"),
        (
            "FileWork.graphql",
            "mutation FileWork($input: FileWorkInput!) { fileWork(input: $input) { item { id } problem } }"
        ),
        (
            "SessionChanged.graphql",
            "subscription SessionChanged($id: ID!, $participant: ID!) { sessionChanged(id: $id, participant: $participant) { id participants } }"
        ),
    ];

    // Code an app writes against the generated client: it must compile, so the client's shape is what is promised.
    private const string TrackerCaller = """
        using System.Threading;
        using System.Threading.Tasks;
        using Trax.Client;

        namespace Tracker.Client;

        internal static class Caller
        {
            public static async Task<string> FollowAsync(ITrackerClient tracker, CancellationToken cancellationToken)
            {
                var answer = await tracker.ItemAsync(new ItemVariables { Id = "42" }, cancellationToken);
                var title = answer.Data?.Item?.Title ?? "";
                var all = await tracker.ItemsAsync(cancellationToken: cancellationToken);
                var filed = await tracker.FileWorkAsync(
                    new FileWorkVariables
                    {
                        Input = new FileWorkInput { IdempotencyKey = "k", Title = "t", Kind = ItemKind.PullRequest },
                    },
                    cancellationToken
                );
                await foreach (
                    var change in tracker.SessionChangedAsync(
                        new SessionChangedVariables { Id = "s", Participant = "kim" },
                        cancellationToken
                    )
                )
                {
                    switch (change)
                    {
                        case TraxStreamEvent<SessionChangedResult>.Next next:
                            title += next.Data.SessionChanged.Participants.Count;
                            break;
                        case TraxStreamEvent<SessionChangedResult>.Ended { Reason: TraxStreamEndReason.Refused or TraxStreamEndReason.Lost }:
                            return "read again";
                    }
                }
                return title + all.Data?.Items.Count + filed.Data?.FileWork.Problem;
            }

            public static ITrackerClient Make(TraxClient client) => new TrackerClient(client);
        }
        """;

    /// <summary>
    /// A schema someone else owns, with a subscription among its documents: the command writes the documents and a
    /// typed client that compile against Trax.Client, the subscription an <c>IAsyncEnumerable</c> of its events.
    /// </summary>
    [Test]
    public async Task A_foreign_schema_with_a_subscription_generates_a_dotnet_client_that_compiles()
    {
        var dir = Directory.CreateTempSubdirectory("trax-client-schema-");
        var cwd = Directory.GetCurrentDirectory();
        try
        {
            await WriteTrackerAsync(dir.FullName).ConfigureAwait(false);
            Directory.SetCurrentDirectory(dir.FullName);

            var run = await RunTrackerClientAsync().ConfigureAwait(false);

            run.ExitCode.Should().Be(0, run.Stderr + run.Stdout);
            var written = Written(Path.Combine(dir.FullName, "Tracker"));
            written
                .Should()
                .Equal(
                    "Documents/FileWork.g.cs",
                    "Documents/Item.g.cs",
                    "Documents/Items.g.cs",
                    "Documents/SessionChanged.g.cs",
                    "TrackerClient.g.cs",
                    "Types.g.cs"
                );
            var client = await File.ReadAllTextAsync(
                    Path.Combine(dir.FullName, "Tracker", "TrackerClient.g.cs")
                )
                .ConfigureAwait(false);
            client
                .Should()
                .Contain("internal interface ITrackerClient")
                .And.Contain(
                    "global::System.Collections.Generic.IAsyncEnumerable<global::Trax.Client.TraxStreamEvent<SessionChangedResult>> SessionChangedAsync("
                )
                .And.Contain("client.SubscribeAsync(");

            (
                await CompileWrittenAsync(Path.Combine(dir.FullName, "Tracker"), written)
                    .ConfigureAwait(false)
            )
                .Should()
                .BeEmpty("the client is written to compile, without warnings, against Trax.Client");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// A schema whose owner wrapped a description over lines in a <c>"…"</c> string, which GraphQL forbids, is
    /// read as the block string it means, so the client is written from the file as published.
    /// </summary>
    [Test]
    public async Task A_schema_with_a_description_wrapped_over_lines_generates_its_client()
    {
        var dir = Directory.CreateTempSubdirectory("trax-client-wrapped-");
        var cwd = Directory.GetCurrentDirectory();
        try
        {
            await WriteTrackerAsync(dir.FullName).ConfigureAwait(false);
            await File.WriteAllTextAsync(
                    Path.Combine(dir.FullName, "tracker.graphql"),
                    TrackerSchema.Replace(
                        "\"An item, or null when the caller may not see it.\"",
                        "\"An item, or null when\n  the caller may not see it.\"",
                        StringComparison.Ordinal
                    )
                )
                .ConfigureAwait(false);
            Directory.SetCurrentDirectory(dir.FullName);

            var run = await RunTrackerClientAsync().ConfigureAwait(false);

            run.ExitCode.Should().Be(0, run.Stderr + run.Stdout);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
            dir.Delete(recursive: true);
        }
    }

    [TestCase(
        new[] { "--target", "dotnet", "--manifest", "manifest.json" },
        "--target dotnet writes the client of a schema"
    )]
    [TestCase(
        new[] { "--schema", "tracker.graphql", "--manifest", "manifest.json" },
        "leave out --manifest and --operations"
    )]
    [TestCase(new[] { "--schema", "tracker.graphql", "--target", "react" }, "give --target dotnet")]
    [TestCase(
        new[] { "--manifest", "manifest.json", "--name", "Tracker" },
        "give it with --schema"
    )]
    public async Task The_command_refuses_options_that_do_not_go_with_a_schema_client(
        string[] options,
        string message
    )
    {
        var run = await CommandOutput
            .InvokeAsync(ClientCommand.Create().Parse([.. options, "--out", "out"]))
            .ConfigureAwait(false);

        run.ExitCode.Should().Be(1);
        run.Stderr.Should().Contain(message);
    }

    [Test]
    public void A_subscription_that_selects_two_fields_is_refused()
    {
        var act = () =>
            Trax.Cli.Clients.ClientGenerator.RenderSchemaCSharp(
                new Trax.Cli.Clients.SchemaClientOptions(
                    TrackerSchema,
                    [
                        new Trax.Cli.Clients.ClientDocumentFile(
                            "ops/Both.graphql",
                            "subscription Both($id: ID!, $p: ID!) { a: sessionChanged(id: $id, participant: $p) { id } b: sessionChanged(id: $id, participant: $p) { id } }"
                        ),
                    ],
                    "Tracker"
                ),
                "Tracker.Client"
            );

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*'Both' is a subscription, which selects exactly one field.*");
    }

    private static async Task WriteTrackerAsync(string dir)
    {
        await File.WriteAllTextAsync(Path.Combine(dir, "tracker.graphql"), TrackerSchema)
            .ConfigureAwait(false);
        Directory.CreateDirectory(Path.Combine(dir, "ops"));
        foreach (var (name, text) in TrackerDocuments)
            await File.WriteAllTextAsync(Path.Combine(dir, "ops", name), text)
                .ConfigureAwait(false);
    }

    // Every file under the folder, by its path under it, in order.
    private static List<string> Written(string outDir) =>
        Directory
            .EnumerateFiles(outDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(outDir, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

    private static async Task<List<string>> CompileWrittenAsync(string outDir, List<string> written)
    {
        var sources = new List<(string Path, string Text)>();
        foreach (var file in written)
            sources.Add(
                (
                    file,
                    await File.ReadAllTextAsync(Path.Combine(outDir, file)).ConfigureAwait(false)
                )
            );
        sources.Add(("Caller.cs", TrackerCaller));
        return CompileAgainstTraxClient(sources)
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d => d.ToString())
            .ToList();
    }

    private static async Task<CommandOutput> RunTrackerClientAsync() =>
        await CommandOutput
            .InvokeAsync(
                await TraxCommandLine
                    .ParseAsync([
                        "client",
                        "--schema",
                        "tracker.graphql",
                        "--documents",
                        "ops/*.graphql",
                        "--target",
                        "dotnet",
                        "--out",
                        "Tracker",
                    ])
                    .ConfigureAwait(false)
            )
            .ConfigureAwait(false);

    // Compiles the sources against every assembly the tests run with, Trax.Client among them.
    private static IEnumerable<Diagnostic> CompileAgainstTraxClient(
        IEnumerable<(string Path, string Text)> sources
    )
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES").NotNull())
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        return CSharpCompilation
            .Create(
                "SchemaClient" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture),
                sources.Select(s => CSharpSyntaxTree.ParseText(s.Text, path: s.Path)),
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            )
            .GetDiagnostics();
    }
}
