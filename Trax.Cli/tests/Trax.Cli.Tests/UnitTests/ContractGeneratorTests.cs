using System.Globalization;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Trax.Cli.Commands;
using Trax.Cli.Generator;
using Trax.Cli.Generator.Contracts;
using Trax.Cli.Tests.Fakes;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// <c>trax generate --contract</c>: a train per query and mutation field, a topic train and an answering train per
/// subscription field, each shaped as <c>AddContractSchema</c> checks it at startup, and the registration that maps
/// every field and records the file's SHA-256 for <c>--check</c>.
/// </summary>
public class ContractGeneratorTests
{
    private const string Project = "Acme.Tracker";

    private static string Fixture(params string[] parts) =>
        Path.Combine([TestContext.CurrentContext.TestDirectory, "Fixtures", .. parts]);

    private static async Task<ContractSchema> TrackerAsync() =>
        await ContractSchema
            .ReadAsync(Fixture("Contracts", "tracker.graphql"))
            .ConfigureAwait(false);

    private static string Snapshot(ContractSchema contract)
    {
        var writer = new ContractWriter(contract, Project);
        var sb = new StringBuilder();
        foreach (var file in writer.TrainsFiles().OrderBy(f => f.Path, StringComparer.Ordinal))
            sb.Append($"=== {Project}.Trains/{file.Path}\n").Append(file.Text);
        sb.Append($"=== {Project}.Hub/{writer.RegistrationFile}\n")
            .Append(writer.Registration($"{Project}.Hub"));
        return sb.ToString();
    }

    /// <summary>
    /// The whole generated contract, against the committed snapshot. A difference writes
    /// <c>tracker.received.txt</c> beside the snapshot in the source tree: read it, and copy it over the
    /// snapshot when the change is meant.
    /// </summary>
    [Test]
    public async Task The_tracker_contract_generates_the_committed_snapshot()
    {
        var received = Snapshot(await TrackerAsync().ConfigureAwait(false));
        var expected = await File.ReadAllTextAsync(Fixture("Snapshots", "tracker.txt"))
            .ConfigureAwait(false);

        if (
            !string.Equals(
                received,
                expected.Replace("\r\n", "\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            )
        )
        {
            var source = Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..",
                "..",
                "..",
                "Fixtures",
                "Snapshots",
                "tracker.received.txt"
            );
            await File.WriteAllTextAsync(source, received).ConfigureAwait(false);
        }
        received.Should().Be(expected.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// The subscription WHEN the schema has one: a topic train answering the topic's name and an answering train
    /// answering the field's type, both taking the field's arguments, and the mapping that names them.
    /// </summary>
    [Test]
    public async Task A_subscription_gets_a_topic_train_an_answering_train_and_its_mapping()
    {
        var contract = await TrackerAsync().ConfigureAwait(false);
        var writer = new ContractWriter(contract, Project);
        var files = writer
            .TrainsFiles()
            .ToDictionary(f => f.Path, f => f.Text, StringComparer.Ordinal);
        const string folder = "Trains/SessionChangeds/SessionChanged/";

        files[folder + "ISessionChangedTopicTrain.cs"]
            .Should()
            .Contain("IServiceTrain<SessionChangedInput, string>");
        files[folder + "ISessionChangedTrain.cs"]
            .Should()
            .Contain(
                "IServiceTrain<SessionChangedInput, global::Acme.Tracker.Trains.Models.Session>"
            );
        files[folder + "SessionChangedInput.cs"]
            .Should()
            .Contain("public required string Id { get; init; }")
            .And.Contain("public required string Participant { get; init; }");
        writer
            .Registration("Acme.Tracker.Hub")
            .Should()
            .Contain(
                ".Field(\"Subscription.sessionChanged\", f => f.Topic<global::Acme.Tracker.Trains.SessionChangeds.SessionChanged.ISessionChangedTopicTrain>().AnswerWith<global::Acme.Tracker.Trains.SessionChangeds.SessionChanged.ISessionChangedTrain>())"
            )
            .And.Contain(
                ".Field(\"Mutation.fileWork\", f => f.Train<global::Acme.Tracker.Trains.FileWorks.FileWork.IFileWorkTrain>().Idempotent(\"input.idempotencyKey\"))"
            )
            .And.Contain($"SchemaSha256 = \"{contract.Sha256}\"");
    }

    /// <summary>
    /// An idempotent mutation keeps its answers per caller, so <c>AddContractSchema</c> refuses one on a
    /// <c>[TraxAllowAnonymous]</c> train: its stub does not suggest that attribute, while other fields' do.
    /// </summary>
    [Test]
    public async Task An_idempotent_mutation_stub_does_not_suggest_allowing_anonymous_callers()
    {
        var files = new ContractWriter(await TrackerAsync().ConfigureAwait(false), Project)
            .TrainsFiles()
            .ToDictionary(f => f.Path, f => f.Text, StringComparer.Ordinal);

        files["Trains/FileWorks/FileWork/FileWorkTrain.cs"]
            .Should()
            .NotContain("[TraxAllowAnonymous] instead")
            .And.Contain("idempotent");
        files["Trains/Items/Item/ItemTrain.cs"].Should().Contain("[TraxAllowAnonymous] instead");
    }

    /// <summary>
    /// A root field the schema lets answer null, such as <c>Query.item</c> ("null when the caller may not see
    /// it"), gets a train whose output may be null, which <c>AddContractSchema</c> serves as null.
    /// </summary>
    [Test]
    public async Task A_nullable_root_field_gets_a_train_whose_output_may_be_null()
    {
        var files = new ContractWriter(await TrackerAsync().ConfigureAwait(false), Project)
            .TrainsFiles()
            .ToDictionary(f => f.Path, f => f.Text, StringComparer.Ordinal);

        files["Trains/Items/Item/IItemTrain.cs"]
            .Should()
            .Contain("IServiceTrain<ItemInput, global::Acme.Tracker.Trains.Models.Item?>")
            .And.NotContain("cannot be null");
        files["Trains/Items/Item/Junctions/ItemJunction.cs"]
            .Should()
            .Contain("Task<global::Acme.Tracker.Trains.Models.Item?> Run(ItemInput input)");
    }

    /// <summary>
    /// A description its owner wrapped over lines in a <c>"…"</c> string, which GraphQL forbids, is read as the
    /// block string it means, as <c>AddContractSchema</c> reads it, so the file is generated from as written.
    /// </summary>
    [Test]
    public async Task A_description_wrapped_over_lines_is_read_as_its_lines()
    {
        var file = Path.Combine(
            Directory.CreateTempSubdirectory("trax-contract-wrapped-").FullName,
            "tracker.graphql"
        );
        await File.WriteAllTextAsync(
                file,
                "type Query {\n  \"One live session, read on join and\n  when the push is refused.\"\n  session(id: ID!): String\n}\n"
            )
            .ConfigureAwait(false);
        try
        {
            var contract = await ContractSchema.ReadAsync(file).ConfigureAwait(false);

            new ContractWriter(contract, Project)
                .TrainsFiles()
                .Single(f => f.Path.EndsWith("ISessionTrain.cs", StringComparison.Ordinal))
                .Text.Should()
                .Contain("One live session, read on join and")
                .And.Contain("when the push is refused.");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file).NotNull(), recursive: true);
        }
    }

    /// <summary>
    /// The trains compile against the Trax the tests run with, and the registration against a stand-in for
    /// <c>Trax.Api.GraphQL</c>'s builders, which this folder may not reference.
    /// </summary>
    [Test]
    public async Task The_generated_trains_and_registration_compile()
    {
        var contract = await TrackerAsync().ConfigureAwait(false);
        var writer = new ContractWriter(contract, Project);
        var sources = writer
            .TrainsFiles()
            .Select(f => (f.Path, f.Text))
            .Append(("Registration.cs", writer.Registration($"{Project}.Hub")))
            .Append(("TraxApiStandIn.cs", TraxApiStandIn))
            .Append(
                (
                    "GlobalUsings.cs",
                    "global using System;\nglobal using System.Collections.Generic;\nglobal using System.Linq;\nglobal using System.Threading.Tasks;\n"
                )
            );

        Compile(sources)
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d => d.ToString())
            .Should()
            .BeEmpty();
    }

    /// <summary>
    /// What the generator writes keeps to the analyzer profile a Trax host builds under: a field with no arguments
    /// takes a record with no braces (TRX0206), and the registration maps each root type in methods of at most
    /// eight fields, so no method grows past TRX0051's limit however many fields the file has.
    /// </summary>
    [Test]
    public void The_generated_code_keeps_to_the_analyzer_profile()
    {
        var fields = string.Join(
            '\n',
            Enumerable
                .Range(1, 20)
                .Select(i => "f" + i.ToString(CultureInfo.InvariantCulture) + ": String")
        );
        var writer = new ContractWriter(
            ContractSchema.Read(
                "wide.graphql",
                Encoding.UTF8.GetBytes($"type Query {{\n{fields}\n}}")
            ),
            Project
        );

        writer
            .TrainsFiles()
            .Single(f => f.Path.EndsWith("/F1Input.cs", StringComparison.Ordinal))
            .Text.Should()
            .Contain("public record F1Input;")
            .And.NotContain("{");
        var registration = writer.Registration("Acme.Hub");
        registration
            .Should()
            .Contain(
                "private static global::Trax.Api.GraphQL.Contracts.ContractSchemaBuilder Queries("
            )
            .And.Contain("Queries2(")
            .And.Contain("Queries3(")
            .And.NotContain("Queries4(");
        registration.Split(".Field(").Length.Should().Be(21, "every field is still mapped");
    }

    [TestCase("interface Node { id: ID! }", "Interface")]
    [TestCase("scalar DateTime", "custom")]
    [TestCase("union Found = Query", "Union")]
    [TestCase("enum Level { low }", "UPPER_SNAKE")]
    [TestCase("type Holder { child(id: ID!): String }", "takes arguments")]
    [TestCase("type Holder { at: Instant }", "Instant")]
    [TestCase("type Holder { root: Query }", "Holder.root is the root type Query*")]
    [TestCase(
        "type Mutation { act(from: Query): String }",
        "Mutation.act(from) is the root type Query*"
    )]
    [TestCase(
        "type Mutation { act(holder: Holder): String }\ntype Holder { a: String }",
        "Mutation.act(holder) is the object type Holder*input*"
    )]
    [TestCase(
        "input Filter { holder: Holder }\ntype Holder { a: String }",
        "Filter.holder is the object type Holder*input*"
    )]
    [TestCase(
        "type Holder { filter: Filter }\ninput Filter { a: String }",
        "Holder.filter is the input type Filter*output*"
    )]
    [TestCase(
        "type Mutation { act: Filter }\ninput Filter { a: String }",
        "Mutation.act is the input type Filter*output*"
    )]
    [TestCase(
        "type Mutation { sessionTopic: String }\ntype Subscription { session: String }",
        "*Mutation.sessionTopic and the topic train of Subscription.session both make SessionTopic*"
    )]
    [TestCase(
        "type Subscription { session: String\n  sessionTopic: String }",
        "*Subscription.sessionTopic and the topic train of Subscription.session both make SessionTopic*"
    )]
    [TestCase(
        "type Mutation { item(itemInput: String, itemInputValue: String): String }",
        "*Mutation.item(itemInput) and Mutation.item(itemInputValue) both make the C# member ItemInputValue*"
    )]
    [TestCase("type Item { a: Int }\ntype Item { b: Int }", "*the type Item is declared twice*")]
    [TestCase("type Item { a: Int }\ninput Item { b: Int }", "*the type Item is declared twice*")]
    [TestCase("enum Level { LOW }\ntype Level { a: Int }", "*the type Level is declared twice*")]
    [TestCase("type ID { a: Int }", "*the type ID is a built-in scalar*")]
    [TestCase("enum String { A }", "*the type String is a built-in scalar*")]
    [TestCase("enum Level { LOW HIGH LOW }", "*the enum value Level.LOW is declared twice*")]
    public void What_a_contract_schema_cannot_serve_is_refused_naming_it(string sdl, string named)
    {
        var act = () =>
            ContractSchema.Read(
                "x.graphql",
                Encoding.UTF8.GetBytes("type Query { ping: String }\n" + sdl)
            );

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{named}*");
    }

    /// <summary>
    /// The file's name goes into the hub's csproj, so one whose extension is not .graphql or .graphqls, which could
    /// carry XML or MSBuild metacharacters, is refused before anything is written.
    /// </summary>
    [TestCase("tracker.gr\"aph<ql")]
    [TestCase("tracker.txt")]
    [TestCase("tracker")]
    [TestCase("tra<ck>er.graphql")]
    public async Task A_contract_file_that_is_not_graphql_is_refused_before_anything_is_written(
        string fileName
    )
    {
        var output = Path.Combine(Path.GetTempPath(), $"trax-contract-name-{Guid.NewGuid():N}");
        var contract = ContractSchema.Read(
            fileName,
            await File.ReadAllBytesAsync(Fixture("Contracts", "tracker.graphql"))
                .ConfigureAwait(false)
        );

        var act = () =>
            new TraxProjectGenerator((_, _) => Task.CompletedTask).GenerateContractAsync(
                contract,
                output,
                Project,
                force: false
            );

        (
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
        ).WithMessage("*ending in .graphql or .graphqls*");
        Directory.Exists(output).Should().BeFalse();
    }

    [Test]
    public async Task The_hub_serves_the_file_and_calls_the_registration_from_AddTraxGraphQL()
    {
        var hub = Directory.CreateTempSubdirectory("trax-contract-hub-");
        try
        {
            File.Copy(
                Fixture("HubTemplate", "Program.cs.txt"),
                Path.Combine(hub.FullName, "Program.cs")
            );
            await File.WriteAllTextAsync(
                    Path.Combine(hub.FullName, $"{Project}.Hub.csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n</Project>\n"
                )
                .ConfigureAwait(false);

            await TraxProjectGenerator
                .WriteContractHubAsync(
                    await TrackerAsync().ConfigureAwait(false),
                    hub.FullName,
                    Project
                )
                .ConfigureAwait(false);

            (
                await File.ReadAllTextAsync(Path.Combine(hub.FullName, "Program.cs"))
                    .ConfigureAwait(false)
            )
                .Should()
                .Contain(
                    "AddTraxGraphQL(graphql =>\n    global::Acme.Tracker.Hub.TrackerContract.AddTrackerContract(graphql)\n        .AddDbContext<AppDbContext>()"
                );
            (
                await File.ReadAllTextAsync(Path.Combine(hub.FullName, $"{Project}.Hub.csproj"))
                    .ConfigureAwait(false)
            )
                .Should()
                .Contain(
                    "<None Update=\"contracts/tracker.graphql\" CopyToOutputDirectory=\"PreserveNewest\" />"
                );
            (
                await File.ReadAllBytesAsync(
                        Path.Combine(hub.FullName, "contracts", "tracker.graphql")
                    )
                    .ConfigureAwait(false)
            )
                .Should()
                .Equal(
                    await File.ReadAllBytesAsync(Fixture("Contracts", "tracker.graphql"))
                        .ConfigureAwait(false)
                );
        }
        finally
        {
            hub.Delete(recursive: true);
        }
    }

    /// <summary>
    /// <c>--check</c>: the same file passes; a changed file passes while every field has its train, and fails,
    /// naming the field, once one has none.
    /// </summary>
    [Test]
    public async Task Check_fails_only_when_the_file_changed_and_a_field_has_no_train()
    {
        var dir = Directory.CreateTempSubdirectory("trax-contract-check-");
        try
        {
            var original = await TrackerAsync().ConfigureAwait(false);
            var registration = Path.Combine(dir.FullName, "Registration.cs");
            await File.WriteAllTextAsync(
                    registration,
                    new ContractWriter(original, Project).Registration("Acme")
                )
                .ConfigureAwait(false);
            var text = Encoding.UTF8.GetString(original.Bytes);
            var reworded = ContractSchema.Read(
                original.FileName,
                Encoding.UTF8.GetBytes(
                    text.Replace("Who the caller", "Whom the caller", StringComparison.Ordinal)
                )
            );
            var grown = ContractSchema.Read(
                original.FileName,
                Encoding.UTF8.GetBytes(
                    text.Replace(
                        "  me: Person!",
                        "  me: Person!\n  people: [Person!]!",
                        StringComparison.Ordinal
                    )
                )
            );

            var same = await CheckAsync(original, registration).ConfigureAwait(false);
            var changed = await CheckAsync(reworded, registration).ConfigureAwait(false);
            var unmapped = await CheckAsync(grown, registration).ConfigureAwait(false);

            (same.Code, changed.Code, unmapped.Code).Should().Be((0, 0, 1));
            changed.Output.Should().Contain("every field still has a train");
            unmapped.Output.Should().Contain("NO TRAIN Query.people");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// WHEN <c>--path /ollo/graphql</c> is given, the registration serves the file there; without it, at
    /// <c>/&lt;file stem&gt;/graphql</c>.
    /// </summary>
    [Test]
    public async Task The_registration_serves_the_file_at_the_given_path_else_at_its_stem()
    {
        var contract = await TrackerAsync().ConfigureAwait(false);

        var at = new ContractWriter(contract, Project, "/ollo/graphql").Registration("Acme");
        var stem = new ContractWriter(contract, Project).Registration("Acme");

        at.Should()
            .Contain("contract.FromFile(\"contracts/tracker.graphql\").At(\"/ollo/graphql\")")
            .And.Contain("Serves tracker.graphql at /ollo/graphql,")
            .And.NotContain("/tracker/graphql");
        stem.Should().Contain(".At(\"/tracker/graphql\")");
    }

    /// <summary>
    /// <c>--check</c> reads a registration generated with <c>--path</c> as it reads any other: by its recorded hash
    /// and its <c>.Field("…")</c> mappings, never its path.
    /// </summary>
    [Test]
    public async Task Check_reads_a_registration_generated_with_a_path()
    {
        var dir = Directory.CreateTempSubdirectory("trax-contract-check-path-");
        try
        {
            var original = await TrackerAsync().ConfigureAwait(false);
            var registration = Path.Combine(dir.FullName, "Registration.cs");
            await File.WriteAllTextAsync(
                    registration,
                    new ContractWriter(original, Project, "/ollo/graphql").Registration("Acme")
                )
                .ConfigureAwait(false);
            var reworded = ContractSchema.Read(
                original.FileName,
                Encoding.UTF8.GetBytes(
                    Encoding
                        .UTF8.GetString(original.Bytes)
                        .Replace("Who the caller", "Whom the caller", StringComparison.Ordinal)
                )
            );

            var same = await CheckAsync(original, registration).ConfigureAwait(false);
            var changed = await CheckAsync(reworded, registration).ConfigureAwait(false);

            (same.Code, changed.Code).Should().Be((0, 0));
            changed.Output.Should().Contain("every field still has a train");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// <c>--check</c> reads the recorded hash of a registration CSharpier wrapped, with the string on the line after
    /// <c>SchemaSha256 =</c>, as it reads it on one line: the unchanged file is the file it was generated from.
    /// </summary>
    [Test]
    public async Task Check_reads_the_hash_of_a_registration_whose_line_was_wrapped()
    {
        var dir = Directory.CreateTempSubdirectory("trax-contract-check-wrapped-");
        try
        {
            var original = await TrackerAsync().ConfigureAwait(false);
            var registration = Path.Combine(dir.FullName, "Registration.cs");
            await File.WriteAllTextAsync(
                    registration,
                    new ContractWriter(original, Project)
                        .Registration("Acme")
                        .Replace(
                            "SchemaSha256 = \"",
                            "SchemaSha256 =\n        \"",
                            StringComparison.Ordinal
                        )
                )
                .ConfigureAwait(false);

            var (code, output) = await CheckAsync(original, registration).ConfigureAwait(false);

            code.Should().Be(0);
            output.Should().Contain("is the file").And.NotContain("changed since");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// WHEN writing the generated projects fails with an I/O error (a locked or read-only file under the output),
    /// <c>trax generate --contract</c> says so on one line and exits 1, as <c>trax client --schema</c> does, rather
    /// than end in a stack trace.
    /// </summary>
    [TestCase("IOException")]
    [TestCase("UnauthorizedAccessException")]
    public async Task An_io_error_while_generating_is_one_line_and_exit_1(string kind)
    {
        var output = Path.Combine(Path.GetTempPath(), $"trax-contract-io-{Guid.NewGuid():N}");
        Exception error = string.Equals(kind, "IOException", StringComparison.Ordinal)
            ? new IOException("The file 'Hub.csproj' is locked.")
            : new UnauthorizedAccessException("Access to 'Hub.csproj' is denied.");
        try
        {
            var run = await CommandOutput
                .OfAsync(
                    (o, e) =>
                        GenerateCommand.HandleAsync(
                            new FileInfo(Fixture("Contracts", "tracker.graphql")),
                            new DirectoryInfo(output),
                            Project,
                            type: null,
                            force: true,
                            o,
                            e,
                            new TraxProjectGenerator((_, _) => Task.FromException(error)),
                            contract: true
                        )
                )
                .ConfigureAwait(false);

            run.ExitCode.Should().Be(1);
            run.Stderr.Trim().Should().Be(error.Message);
        }
        finally
        {
            if (Directory.Exists(output))
                Directory.Delete(output, recursive: true);
        }
    }

    private static async Task<(int Code, string Output)> CheckAsync(
        ContractSchema contract,
        string registration
    )
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await ContractCheck
            .RunAsync(contract, registration, stdout, stderr)
            .ConfigureAwait(false);
        return (code, stdout.ToString() + stderr);
    }

    private static IEnumerable<Diagnostic> Compile(IEnumerable<(string Path, string Text)> sources)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES").NotNull())
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        return CSharpCompilation
            .Create(
                "Contract" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture),
                sources.Select(s => CSharpSyntaxTree.ParseText(s.Text, path: s.Path)),
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            )
            .GetDiagnostics();
    }

    // The members of Trax.Api.GraphQL the registration calls, with their signatures.
    private const string TraxApiStandIn = """
        namespace Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder
        {
            public partial class TraxGraphQLBuilder
            {
                public TraxGraphQLBuilder AddContractSchema(
                    string name,
                    System.Func<Trax.Api.GraphQL.Contracts.ContractSchemaBuilder, Trax.Api.GraphQL.Contracts.ContractSchemaBuilder> configure
                ) => this;
            }
        }

        namespace Trax.Api.GraphQL.Contracts
        {
            public sealed class ContractSchemaBuilder
            {
                public ContractSchemaBuilder FromFile(string path) => this;
                public ContractSchemaBuilder At(string path) => this;
                public ContractSchemaBuilder Field(string coordinate, System.Func<ContractFieldBuilder, ContractFieldBuilder> map) => this;
            }

            public sealed class ContractFieldBuilder
            {
                public ContractFieldBuilder Train<TTrain>() where TTrain : class => this;
                public ContractFieldBuilder Idempotent(string argumentPath) => this;
                public ContractFieldBuilder Topic<TTopicTrain>() where TTopicTrain : class => this;
                public ContractFieldBuilder AnswerWith<TTrain>() where TTrain : class => this;
            }
        }
        """;
}
