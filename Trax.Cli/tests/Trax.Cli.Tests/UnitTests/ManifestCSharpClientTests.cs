using System.Globalization;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Trax.Cli.Clients;
using Trax.Cli.Commands;
using Trax.Cli.Tests.Fakes;
using Trax.Core.Extensions;
using Trax.StateMachine;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// <c>trax client --target dotnet --manifest</c> writes a .NET client of a host over <c>Trax.Client</c>: a class per
/// machine with a method per operation answering a typed snapshot, a method per document the app wrote against the
/// host's trains and query models, and one per view and push, each sent by the id the host registered. The shop of the
/// book is the manifest: what it commits is what a host exports.
/// </summary>
public class ManifestCSharpClientTests
{
    // Code a test or an agent writes against the shop's client: it must compile, so the client's shape is what is
    // promised.
    private const string ShopCaller = """
        using System.Threading;
        using System.Threading.Tasks;
        using Trax.Client;

        namespace Shop.Client;

        internal static class Caller
        {
            public static async Task<string> RunAsync(ITraxTransport transport, CancellationToken cancellationToken)
            {
                var shop = new ShopClient(transport);
                var checkout = shop.Checkout;
                var started = await checkout.StartAsync(cancellationToken: cancellationToken);
                var id = started.Data?.Id ?? default;
                var answer = await checkout.SetLinesAsync(
                    id,
                    new LinesInput { Lines = [new CartLineInput { Sku = "MUG", Quantity = 2 }] },
                    cancellationToken: cancellationToken
                );
                CheckoutMachineState? state = answer.Data?.State;
                RefusalCode? code = answer.Data?.Problem?.Code;
                var lines = answer.Data?.Context?.Lines?.Count;
                var placed = await checkout.PlaceOrderAsync(id, requestId: "d", cancellationToken: cancellationToken);
                var read = await checkout.GetAsync(id, cancellationToken);
                var gone = await checkout.DiscardAsync(id, cancellationToken: cancellationToken);
                var order = await shop.PlaceOrderAsync(
                    new PlaceOrderInput { Lines = [], PaymentToken = "tok_visa" },
                    cancellationToken
                );
                var mine = await shop.MyOrdersAsync(cancellationToken);
                var returns = await shop.ReturnsViewAsync(cancellationToken);
                await foreach (var change in checkout.ChangedAsync(id, cancellationToken))
                    if (change is TraxStreamEvent<CheckoutChange>.Next next)
                        state = next.Data.State;
                await foreach (var view in shop.ReturnsViewChangedAsync(cancellationToken))
                    if (view is TraxStreamEvent<ReturnsViewResult>.Next next)
                        lines = next.Data.OrderReturn.Count;
                return $"{state}{code}{lines}{placed.Code}{read.Data?.Revision}{gone.Data?.Discarded}"
                    + $"{order.Data?.Output?.OrderId}{mine.Data?.Nodes?.Count}{returns.Data?.OrderReturn.Count}";
            }
        }
        """;

    [Test]
    public async Task The_shop_manifest_generates_a_client_that_compiles_and_sends_the_hosts_ids()
    {
        var shop = await ShopAsync().ConfigureAwait(false);

        var files = ClientGenerator.RenderManifestCSharp(shop.Options, "Shop.Client");

        files
            .Select(f => f.Path)
            .Should()
            .Equal(
                "Documents/Catalogue.g.cs",
                "Documents/MyOrders.g.cs",
                "Documents/PlaceOrder.g.cs",
                "Machines/Checkout.g.cs",
                "Machines/OrderReturn.g.cs",
                "ShopClient.g.cs",
                "Types.g.cs",
                "Views.g.cs",
                "trax.documents.json"
            );
        files
            .Single(f => string.Equals(f.Path, "trax.documents.json", StringComparison.Ordinal))
            .Text.Should()
            .Be(shop.Documents, "the host registers the app's documents from either file");
        var text = string.Concat(files.Select(f => f.Text));
        foreach (
            var id in shop
                .Options.Manifest.Machines.SelectMany(m => m.Documents)
                .Concat(shop.Options.Manifest.Views)
                .Concat(shop.Options.Manifest.ViewPushes)
                .Select(d => d.Id)
        )
            text.Should().Contain($"\"{id}\"", "every document goes by the id the host registered");
        Compile(files, ShopCaller)
            .Should()
            .BeEmpty("the client is written to compile, without warnings, against Trax.Client");
    }

    [Test]
    public async Task An_event_renamed_on_the_host_is_a_compile_error_in_the_code_that_sends_it()
    {
        var shop = await ShopAsync().ConfigureAwait(false);
        var manifest = shop.Options.Manifest;
        var renamed = manifest with
        {
            Machines =
            [
                .. manifest.Machines.Select(m =>
                    m with
                    {
                        Documents =
                        [
                            .. m.Documents.Select(d =>
                                string.Equals(d.Operation, "setLines", StringComparison.Ordinal)
                                    ? d with
                                    {
                                        Operation = "putLines",
                                        Document = d
                                            .Document.Replace(
                                                "CheckoutSetLines",
                                                "CheckoutPutLines",
                                                StringComparison.Ordinal
                                            )
                                            .Replace(
                                                "setLines(",
                                                "putLines(",
                                                StringComparison.Ordinal
                                            ),
                                    }
                                    : d
                            ),
                        ],
                    }
                ),
            ],
        };

        var files = ClientGenerator.RenderManifestCSharp(
            shop.Options with
            {
                Manifest = renamed,
            },
            "Shop.Client"
        );

        Compile(files, ShopCaller)
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("CS1061")
            .And.Contain("SetLinesAsync");
    }

    [Test]
    public async Task A_machine_document_that_selects_another_snapshot_is_refused()
    {
        var shop = await ShopAsync().ConfigureAwait(false);
        var manifest = shop.Options.Manifest;
        var odd = manifest with
        {
            Machines =
            [
                .. manifest.Machines.Select(m =>
                    m with
                    {
                        Documents =
                        [
                            .. m.Documents.Select(d =>
                                string.Equals(d.Operation, "back", StringComparison.Ordinal)
                                    ? d with
                                    {
                                        Document = d.Document.Replace(
                                            " revision ",
                                            " ",
                                            StringComparison.Ordinal
                                        ),
                                    }
                                    : d
                            ),
                        ],
                    }
                ),
            ],
        };

        var act = () =>
            ClientGenerator.RenderManifestCSharp(
                shop.Options with
                {
                    Manifest = odd,
                },
                "Shop.Client"
            );

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*back document of the machine checkout does not select what its get*");
    }

    [Test]
    public async Task The_command_writes_the_client_and_check_passes_until_a_file_drifts()
    {
        var shop = await ShopAsync().ConfigureAwait(false);
        var dir = Directory.CreateTempSubdirectory("trax-client-manifest-cs-");
        var cwd = Directory.GetCurrentDirectory();
        try
        {
            await File.WriteAllTextAsync(
                    Path.Combine(dir.FullName, "manifest.json"),
                    ClientManifest.Write(shop.Options.Manifest)
                )
                .ConfigureAwait(false);
            Directory.CreateDirectory(Path.Combine(dir.FullName, "src", "graphql"));
            foreach (var document in shop.Options.Documents.NotNull())
                await File.WriteAllTextAsync(
                        Path.Combine(dir.FullName, document.Source),
                        document.Text
                    )
                    .ConfigureAwait(false);
            Directory.SetCurrentDirectory(dir.FullName);
            // A machine the host no longer serves, left by an earlier run.
            Directory.CreateDirectory(Path.Combine(dir.FullName, "Shop", "Machines"));
            await File.WriteAllTextAsync(
                    Path.Combine(dir.FullName, "Shop", "Machines", "Gone.g.cs"),
                    "// Generated by trax client from the host's client manifest, for .NET. Do not edit.\n"
                )
                .ConfigureAwait(false);

            var written = await RunAsync().ConfigureAwait(false);
            var current = await RunAsync("--check").ConfigureAwait(false);
            await File.AppendAllTextAsync(
                    Path.Combine(dir.FullName, "Shop", "Machines", "Checkout.g.cs"),
                    "// edited\n"
                )
                .ConfigureAwait(false);
            var stale = await RunAsync("--check").ConfigureAwait(false);

            written.ExitCode.Should().Be(0, written.Stderr + written.Stdout);
            File.Exists(Path.Combine(dir.FullName, "Shop", "Machines", "Gone.g.cs"))
                .Should()
                .BeFalse("a machine the host no longer serves leaves nothing behind");
            File.Exists(Path.Combine(dir.FullName, "Shop", "trax.documents.json"))
                .Should()
                .BeTrue();
            current.ExitCode.Should().Be(0, current.Stderr + current.Stdout);
            stale.ExitCode.Should().Be(1);
            stale.Stdout.Should().Contain("Machines/Checkout.g.cs");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
            dir.Delete(recursive: true);
        }
    }

    [TestCase(new string[0], "give it, such as --name Shop")]
    [TestCase(new[] { "--name", "Shop", "--specifier", "x" }, "are for the TypeScript clients")]
    [TestCase(new[] { "--name", "shop" }, "is not a PascalCase C# identifier")]
    public async Task The_command_refuses_what_does_not_go_with_a_dotnet_client(
        string[] options,
        string message
    )
    {
        var dir = Directory.CreateTempSubdirectory("trax-client-manifest-cs-");
        try
        {
            var manifest = Path.Combine(dir.FullName, "manifest.json");
            await File.WriteAllTextAsync(manifest, ClientManifest.Write(new ClientManifest()))
                .ConfigureAwait(false);

            var run = await CommandOutput
                .InvokeAsync(
                    ClientCommand
                        .Create()
                        .Parse([
                            "--target",
                            "dotnet",
                            "--manifest",
                            manifest,
                            "--out",
                            Path.Combine(dir.FullName, "out"),
                            .. options,
                        ])
                )
                .ConfigureAwait(false);

            run.ExitCode.Should().Be(1);
            run.Stderr.Should().Contain(message);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// The client the Recovery suite's <c>GeneratedClientTests</c> drives the host with is what the generator writes
    /// today from the page's committed manifest and documents. A change to the generator regenerates it, from
    /// <c>Trax.Samples/samples/Recovery/Trax.Samples.Recovery.Client</c>: <c>trax client --target dotnet --manifest
    /// src/trax/manifest.json --documents 'src/graphql/*.graphql' --name Recovery --namespace
    /// Trax.Samples.Recovery.E2E.Generated --out ../../../tests/Trax.Samples.Recovery.E2E/Generated</c>.
    /// </summary>
    [Test]
    public async Task The_recovery_suites_committed_client_is_what_trax_client_generates()
    {
        var (options, generated) = await RecoveryAsync().ConfigureAwait(false);

        var drift = await ClientGenerator
            .CheckManifestCSharpAsync(options, RecoveryNamespace, generated)
            .ConfigureAwait(false);

        drift.Should().BeEmpty("the client is regenerated with trax client --target dotnet");
    }

    /// <summary>
    /// The client the book's tests drive the hub with is what the generator writes today from the shop's committed
    /// manifest and documents (the book-sample job checks the manifest against the hub). A change to the generator
    /// regenerates it, from <c>Trax.Samples/book/Shopfront/web</c>, as chapter 17 does: <c>trax client --target dotnet
    /// --manifest src/trax/manifest.json --documents 'src/graphql/*.graphql' --name Shop --namespace
    /// Shopfront.Tests.Generated --out ../tests/Shopfront.Tests/Generated</c>.
    /// </summary>
    [Test]
    public async Task The_books_committed_client_is_what_trax_client_generates()
    {
        var (options, _) = await ShopAsync().ConfigureAwait(false);
        var generated = Path.GetFullPath(
            Path.Combine(ShopWebDirectory(), "..", "tests", "Shopfront.Tests", "Generated")
        );

        var drift = await ClientGenerator
            .CheckManifestCSharpAsync(options, "Shopfront.Tests.Generated", generated)
            .ConfigureAwait(false);

        drift.Should().BeEmpty("the book's client is regenerated with trax client --target dotnet");
    }

    internal const string RecoveryNamespace = "Trax.Samples.Recovery.E2E.Generated";

    // The Recovery page's manifest and documents, and the folder the suite's client is committed in.
    internal static async Task<(ManifestCSharpOptions Options, string Generated)> RecoveryAsync()
    {
        // Trax.Samples/book/Shopfront/web is three folders below Trax.Samples.
        var samples = Path.GetFullPath(Path.Combine(ShopWebDirectory(), "..", "..", ".."));
        var page = Path.Combine(samples, "samples", "Recovery", "Trax.Samples.Recovery.Client");
        return (
            new ManifestCSharpOptions(
                ClientManifest.Read(
                    await File.ReadAllTextAsync(Path.Combine(page, "src", "trax", "manifest.json"))
                        .ConfigureAwait(false)
                ),
                await DocumentsAsync(Path.Combine(page, "src", "graphql")).ConfigureAwait(false),
                "Recovery"
            ),
            Path.Combine(samples, "tests", "Trax.Samples.Recovery.E2E", "Generated")
        );
    }

    private static async Task<List<ClientDocumentFile>> DocumentsAsync(string folder)
    {
        var documents = new List<ClientDocumentFile>();
        foreach (var path in Directory.GetFiles(folder, "*.graphql").Order(StringComparer.Ordinal))
            documents.Add(
                new ClientDocumentFile(
                    "src/graphql/" + Path.GetFileName(path),
                    await File.ReadAllTextAsync(path).ConfigureAwait(false)
                )
            );
        return documents;
    }

    private static async Task<CommandOutput> RunAsync(params string[] more) =>
        await CommandOutput
            .InvokeAsync(
                await TraxCommandLine
                    .ParseAsync([
                        "client",
                        "--target",
                        "dotnet",
                        "--manifest",
                        "manifest.json",
                        "--documents",
                        "src/graphql/*.graphql",
                        "--name",
                        "Shop",
                        "--out",
                        "Shop",
                        .. more,
                    ])
                    .ConfigureAwait(false)
            )
            .ConfigureAwait(false);

    // The shop's committed manifest, the documents its page wrote, and the trax.documents.json its host registers.
    private static async Task<(ManifestCSharpOptions Options, string Documents)> ShopAsync()
    {
        var web = ShopWebDirectory();
        var documents = await DocumentsAsync(Path.Combine(web, "src", "graphql"))
            .ConfigureAwait(false);
        var manifest = ClientManifest.Read(
            await File.ReadAllTextAsync(Path.Combine(web, "src", "trax", "manifest.json"))
                .ConfigureAwait(false)
        );
        return (
            new ManifestCSharpOptions(manifest, documents, "Shop"),
            (
                await File.ReadAllTextAsync(Path.Combine(web, "src", "trax", "trax.documents.json"))
                    .ConfigureAwait(false)
            ).Replace("\r\n", "\n", StringComparison.Ordinal)
        );
    }

    private static string ShopWebDirectory()
    {
        for (
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            dir is not null;
            dir = dir.Parent
        )
        {
            var web = Path.Combine(dir.FullName, "Trax.Samples", "book", "Shopfront", "web");
            if (File.Exists(Path.Combine(dir.FullName, "global.json")) && Directory.Exists(web))
                return web;
        }
        throw new InvalidOperationException("No Shopfront web directory above the test directory.");
    }

    // Compiles the files and the caller against every assembly the tests run with, Trax.Client among them, and
    // answers every warning and error.
    private static List<string> Compile(IReadOnlyList<ClientFile> files, string caller)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES").NotNull())
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        return CSharpCompilation
            .Create(
                "ManifestClient" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture),
                files
                    .Where(f => f.Path.EndsWith(".cs", StringComparison.Ordinal))
                    .Select(f => CSharpSyntaxTree.ParseText(f.Text, path: f.Path))
                    .Append(CSharpSyntaxTree.ParseText(caller, path: "Caller.cs")),
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            )
            .GetDiagnostics()
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d => d.ToString())
            .ToList();
    }
}
