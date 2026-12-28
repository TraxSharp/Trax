using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Trax.Core.Extensions;
using Trax.Effect.Generators;

namespace Trax.Effect.Tests.Meta.Tests;

/// <summary>
/// A <c>partial</c> service train with no interface gets one written, <c>I{Train}</c> in its own
/// namespace, extending <c>IServiceTrain&lt;TIn, TOut&gt;</c>, the interface a hand-written one
/// would be; any other class is left alone. Each case runs the generator Trax.Effect ships over a
/// snippet compiled in memory.
///
/// <para>Not ADR-enforcing: it pins what the generator writes, which central docs/0007 (the
/// canonical name is the interface's full name) makes the same name either way; the generator
/// itself is a convenience, not a decision between designs.</para>
/// </summary>
[TestFixture]
public class TrainInterfaceGeneratorTests
{
    private const string Prelude = """
        using System;
        using System.Threading.Tasks;
        using Trax.Core.Functional;
        using Trax.Effect.Services.ServiceTrain;

        """;

    [Test]
    public void APartialTrain_GetsItsInterface_UnderTheNameAHandWrittenOneWouldHave()
    {
        var (compilation, problems) = Run(
            """
            namespace Shop.Refunds;

            public sealed record Refund(string Id);

            public sealed partial class RefundTrain : ServiceTrain<Refund, Refund>
            {
                protected override Task<Either<Exception, Refund>> Junctions() =>
                    Task.FromResult(Resolve());
            }
            """
        );

        problems.Should().BeEmpty();

        var contract = compilation.GetTypeByMetadataName("Shop.Refunds.IRefundTrain");
        contract.Should().NotBeNull();
        contract.NotNull().TypeKind.Should().Be(TypeKind.Interface);
        contract.NotNull().DeclaredAccessibility.Should().Be(Accessibility.Public);
        contract
            .NotNull()
            .Interfaces.Select(i => i.ToDisplayString())
            .Should()
            .Equal(
                "Trax.Effect.Services.ServiceTrain.IServiceTrain<Shop.Refunds.Refund, Shop.Refunds.Refund>"
            );
        compilation
            .GetTypeByMetadataName("Shop.Refunds.RefundTrain")
            .NotNull()
            .Interfaces.Should()
            .Contain(contract);
    }

    [Test]
    public void AnInternalTrain_GetsAnInternalInterface()
    {
        var (compilation, problems) = Run(
            """
            namespace Shop;

            internal sealed partial class StockTrain : ServiceTrain<int, int>
            {
                protected override Task<Either<Exception, int>> Junctions() =>
                    Task.FromResult(Resolve());
            }
            """
        );

        problems.Should().BeEmpty();
        compilation
            .GetTypeByMetadataName("Shop.IStockTrain")
            .NotNull()
            .DeclaredAccessibility.Should()
            .Be(Accessibility.Internal);
    }

    [TestCase(
        "public sealed class PlainTrain : ServiceTrain<int, int>",
        "a train that is not partial cannot take an interface from another file"
    )]
    [TestCase(
        "public interface IOwnTrain : IServiceTrain<int, int>;\n"
            + "public sealed partial class OwnTrain : ServiceTrain<int, int>, IOwnTrain",
        "a train with an interface of its own keeps it"
    )]
    [TestCase(
        "public abstract partial class BaseTrain : ServiceTrain<int, int>",
        "an abstract train is never registered"
    )]
    [TestCase(
        "public sealed partial class Other : System.Collections.Generic.List<int>",
        "a class that is not a train is not touched"
    )]
    public void AnythingElse_IsLeftAlone(string declaration, string because)
    {
        var body = declaration.Contains(" Other ", StringComparison.Ordinal)
            ? "{ }"
            : "{ protected override Task<Either<Exception, int>> Junctions() => "
                + "Task.FromResult(Resolve()); }";

        var (compilation, _) = Run($"namespace Shop;\n{declaration} {body}");

        compilation.SyntaxTrees.Should().HaveCount(1, because);
    }

    [Test]
    public void ATrainDeclaredInTwoFiles_GetsOneInterface()
    {
        var (compilation, problems) = Run(
            """
            namespace Shop;

            public sealed partial class SplitTrain : ServiceTrain<int, int>
            {
                protected override Task<Either<Exception, int>> Junctions() =>
                    Task.FromResult(Resolve());
            }
            """,
            """
            namespace Shop;

            public sealed partial class SplitTrain : ServiceTrain<int, int>;
            """
        );

        problems.Should().BeEmpty();
        compilation.SyntaxTrees.Should().HaveCount(3);
    }

    private static (Compilation Compilation, List<string> Problems) Run(params string[] sources)
    {
        var compilation = InMemoryCompilation
            .Of(Prelude + sources[0])
            .AddSyntaxTrees(
                sources
                    .Skip(1)
                    .Select(s =>
                        CSharpSyntaxTree.ParseText(
                            Prelude + s,
                            new CSharpParseOptions(LanguageVersion.Latest)
                        )
                    )
            );

        CSharpGeneratorDriver
            .Create(new TrainInterfaceGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        return (output, InMemoryCompilation.Problems(diagnostics.Concat(output.GetDiagnostics())));
    }
}
