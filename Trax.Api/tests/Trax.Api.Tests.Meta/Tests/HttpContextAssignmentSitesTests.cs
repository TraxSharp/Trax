using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Api.Tests.Meta.Tests;

/// <summary>
/// Only <c>DetachedTrainRun.cs</c> sets <c>IHttpContextAccessor.HttpContext</c>, and it does so on
/// a flow it started itself with the execution context suppressed. The accessor's holder is an
/// AsyncLocal shared by every operation on a socket, so a resolver or service that sets it
/// replaces, or clears, the context the socket's other operations read their caller from.
/// </summary>
/// <remarks>
/// <para>Not ADR-enforcing: it pins a hazard of ASP.NET Core's accessor, which Trax did not choose
/// and has no alternative to weigh; two places that set it were removed as bugs.</para>
/// </remarks>
[TestFixture]
public class HttpContextAssignmentSitesTests
{
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal)
    {
        // Runs a contract train on a flow of its own (ExecutionContext.SuppressFlow), in a scope
        // of its own, so the holder it sets is no one else's.
        "src/Trax.Api.GraphQL/Contracts/DetachedTrainRun.cs",
    };

    [Test]
    public void Only_the_detached_run_sets_the_http_context()
    {
        var offenders = new List<string>();
        foreach (var file in SourceFiles.CSharp("src"))
        {
            var rel = RepoRoot.Relative(file).Replace('\\', '/');
            if (Allowed.Contains(rel))
                continue;
            offenders.AddRange(
                Assignments(File.ReadAllText(file))
                    .Select(l => string.Create(CultureInfo.InvariantCulture, $"{rel}:{l}"))
            );
        }

        offenders
            .Should()
            .BeEmpty(
                "setting IHttpContextAccessor.HttpContext replaces the AsyncLocal every operation on "
                    + "a socket shares; pass the principal or the scope instead"
            );
    }

    [TestCase("class C { void M(IHttpContextAccessor a) { a.HttpContext = null; } }")]
    [TestCase("class C { void M(IHttpContextAccessor a, HttpContext c) { a.HttpContext = c; } }")]
    [TestCase(
        "class C { void M(IHttpContextAccessor a) { a.HttpContext ??= new DefaultHttpContext(); } }"
    )]
    public void A_resolver_that_sets_the_http_context_is_refused(string source) =>
        Assignments(source).Should().ContainSingle();

    [TestCase("class C { bool M(IHttpContextAccessor a) => a.HttpContext == null; }")]
    [TestCase("class C { object M(IHttpContextAccessor a) { var c = a.HttpContext; return c; } }")]
    public void Reading_the_http_context_passes(string source) =>
        Assignments(source).Should().BeEmpty();

    private static IEnumerable<int> Assignments(string source) =>
        CSharpSyntaxTree
            .ParseText(source)
            .GetCompilationUnitRoot()
            .DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Where(a =>
                a.Left
                    is MemberAccessExpressionSyntax { Name.Identifier.Text: "HttpContext" }
                        or MemberBindingExpressionSyntax { Name.Identifier.Text: "HttpContext" }
            )
            .Select(a => a.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
}
