using Microsoft.CodeAnalysis.Diagnostics;
using Trax.Core.Extensions;
using Trax.Effect.Generators;

namespace Trax.Effect.Tests.Meta.Tests;

/// <summary>
/// An inline step whose lambda captures a local, a parameter or the train, or that is an
/// instance method, is a compile error (TRAX001) at the line; a lambda that reads only its own
/// parameters, a static lambda and a static method compile clean. Each case runs the analyzer
/// Trax.Effect ships over a train compiled in memory.
///
/// <para>Not ADR-enforcing: it pins the compile-time form of a refusal the chain reader already
/// makes when a host starts, which the inline-step tests in Trax.Core cover.</para>
/// </summary>
[TestFixture]
public class InlineStepCaptureAnalyzerTests
{
    private const string Train = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Trax.Core.Functional;
        using Trax.Effect.Services.ServiceTrain;

        public sealed record Order(string Id, decimal Price);

        public sealed record Total(decimal Amount);

        public interface IRates { decimal Rate { get; } }

        public sealed class PricingTrain : ServiceTrain<Order, Total>
        {
            private readonly decimal _factor = 2m;

            private decimal Factor => _factor;

            private static Total Static(Order o) => new(o.Price);

            private Total Instance(Order o) => new(o.Price * _factor);

            protected override Task<Either<Exception, Total>> Junctions()
            {
                var local = 3m;
                return Chain("Total", STEP).Resolve();
            }
        }
        """;

    [TestCase("(Order o) => new Total(o.Price * local)", "local")]
    [TestCase("(Order o) => new Total(o.Price * _factor)", "this")]
    [TestCase("(Order o) => new Total(o.Price * Factor)", "this")]
    [TestCase("Instance", "Instance")]
    public async Task ACapturingStep_IsAnError_NamingWhatItCaptures(string step, string captured)
    {
        var diagnostics = await Analyze(step).ConfigureAwait(false);

        diagnostics
            .Should()
            .ContainSingle()
            .Which.Should()
            .Be(
                $"TRAX001: The inline step 'Total' captures '{captured}'. Take it as a parameter, "
                    + "from Memory or the container, or make the step static."
            );
    }

    [TestCase("(Order o) => new Total(o.Price * 2m)")]
    [TestCase("static (Order o) => new Total(o.Price)")]
    [TestCase("(Order o, IRates rates, CancellationToken ct) => new Total(o.Price * rates.Rate)")]
    [TestCase("(Order o) => { var twice = o.Price * 2m; return new Total(twice); }")]
    [TestCase("Static")]
    public async Task AStepThatReadsOnlyItsParameters_IsClean(string step)
    {
        var diagnostics = await Analyze(step).ConfigureAwait(false);

        diagnostics.Should().BeEmpty();
    }

    [Test]
    public void EveryRule_LinksToThePageThatExplainsIt()
    {
        // An IDE shows the help link beside the error; without one the reader has only the
        // message. CodeLinksToDocsResolveTests in Trax.Docs checks the page and anchor exist.
        var rules = typeof(InlineStepCaptureAnalyzer)
            .Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(t))
            .SelectMany(t =>
                ((DiagnosticAnalyzer)Activator.CreateInstance(t).NotNull()).SupportedDiagnostics
            )
            .ToList();

        rules.Should().NotBeEmpty();
        rules
            .Where(r =>
                !r.HelpLinkUri.StartsWith("https://traxsharp.net/docs/", StringComparison.Ordinal)
            )
            .Select(r => r.Id)
            .Should()
            .BeEmpty("each rule Trax.Effect ships links to the docs page that explains it");
        InlineStepCaptureAnalyzer
            .CapturesState.HelpLinkUri.Should()
            .Be("https://traxsharp.net/docs/sdk-reference/train-methods/chain#inline-steps");
    }

    private static async Task<List<string>> Analyze(string step)
    {
        var compilation = InMemoryCompilation.Of(
            Train.Replace("STEP", step, StringComparison.Ordinal)
        );

        InMemoryCompilation
            .Problems(compilation.GetDiagnostics())
            .Where(p => !p.StartsWith("CS0219", StringComparison.Ordinal))
            .Should()
            .BeEmpty("the snippet itself compiles");

        var diagnostics = await InMemoryCompilation
            .Analyze(compilation, new InlineStepCaptureAnalyzer())
            .ConfigureAwait(false);

        return InMemoryCompilation.Problems(diagnostics);
    }
}
