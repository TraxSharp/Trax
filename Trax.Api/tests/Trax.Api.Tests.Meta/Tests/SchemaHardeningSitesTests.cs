using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Api.Tests.Meta.Tests;

/// <summary>
/// Every GraphQL schema this folder builds is served with Trax's protections: the depth and cost
/// limits, the operation cap, the introspection gate, the error filter, the endpoint policy, the
/// audit and the socket rules, all applied by <c>TraxSchemaHardening.Apply</c>. A schema is
/// started only in <c>GraphQLServiceExtensions.cs</c>. The method that calls
/// <c>AddGraphQLServer</c> either calls <c>TraxSchemaHardening.Apply</c> itself, or returns the
/// builder, and then every caller keeps it in a variable and passes that variable to a method that
/// calls <c>TraxSchemaHardening.Apply</c>. A third schema added anywhere else, or added there
/// without the hardening step, fails here.
/// </summary>
/// <remarks>
/// <para>Not ADR-enforcing: it holds a wiring fact, that each schema passes through the one
/// hardening step; each protection that step applies is a decision of its own, held by its own ADR
/// and tests.</para>
/// </remarks>
[TestFixture]
public class SchemaHardeningSitesTests
{
    private const string AllowedFile = "GraphQLServiceExtensions.cs";

    [Test]
    public void Every_schema_is_started_in_one_file_and_hardened()
    {
        var offenders = new List<string>();
        foreach (var file in SourceFiles.CSharp("src"))
        {
            var rel = RepoRoot.Relative(file).Replace('\\', '/');
            offenders.AddRange(
                Offenders(File.ReadAllText(file), Path.GetFileName(file)).Select(o => $"{rel}: {o}")
            );
        }

        offenders
            .Should()
            .BeEmpty(
                "a schema served without TraxSchemaHardening.Apply has no limits, audit or socket "
                    + "rules. Start it in GraphQLServiceExtensions.cs and pass it through the "
                    + "hardening step"
            );
    }

    [Test]
    public void A_schema_started_outside_the_one_file_is_refused() =>
        Offenders(
                "class C { void M(IServiceCollection s) { var b = s.AddGraphQLServer(\"x\"); "
                    + "TraxSchemaHardening.Apply(s, b, p); } }",
                "Elsewhere.cs"
            )
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("outside GraphQLServiceExtensions.cs");

    [Test]
    public void A_schema_started_without_the_hardening_step_is_refused() =>
        Offenders(
                """
                class C
                {
                    void Outer(IServiceCollection s) { Start(s); Wire(s, null); }
                    void Start(IServiceCollection s) { s.AddGraphQLServer("x"); }
                    void Wire(IServiceCollection s, object b) { TraxSchemaHardening.Apply(s, b, p); }
                }
                """,
                AllowedFile
            )
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("Start");

    [Test]
    public void A_returned_schema_whose_caller_hardens_another_is_refused() =>
        Offenders(
                """
                class C
                {
                    void Outer(IServiceCollection s) { var b = Start(s); var c = Other(s); Wire(s, c); }
                    object Start(IServiceCollection s) => s.AddGraphQLServer("x");
                    object Other(IServiceCollection s) => null;
                    void Wire(IServiceCollection s, object b) { TraxSchemaHardening.Apply(s, b, p); }
                }
                """,
                AllowedFile
            )
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("Outer");

    [Test]
    public void A_returned_schema_its_caller_hardens_passes() =>
        Offenders(
                """
                class C
                {
                    void Outer(IServiceCollection s) { var b = Start(s); Wire(s, b); }
                    object Start(IServiceCollection s) => s.AddGraphQLServer("x");
                    void Wire(IServiceCollection s, object b) { TraxSchemaHardening.Apply(s, b, p); }
                }
                """,
                AllowedFile
            )
            .Should()
            .BeEmpty();

    private static IEnumerable<string> Offenders(string source, string fileName)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var starts = root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(i => string.Equals(CalledName(i), "AddGraphQLServer", StringComparison.Ordinal))
            .ToList();
        if (starts.Count == 0)
            return [];

        if (!string.Equals(fileName, AllowedFile, StringComparison.Ordinal))
            return [$"AddGraphQLServer is called outside {AllowedFile}"];

        var offenders = new List<string>();
        foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            var methods = type.Members.OfType<MethodDeclarationSyntax>().ToList();
            var hardening = methods
                .Where(m =>
                    m.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(IsHardening)
                )
                .Select(m => m.Identifier.Text)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var m in methods.Where(m => starts.Exists(s => s.Ancestors().Contains(m))))
            {
                var name = m.Identifier.Text;
                if (hardening.Contains(name))
                    continue;

                if (m.ReturnType is PredefinedTypeSyntax { Keyword.Text: "void" })
                {
                    offenders.Add(
                        $"{name} starts a schema, neither hardens it nor returns it to a caller that does"
                    );
                    continue;
                }

                offenders.AddRange(
                    methods
                        .Where(c => !CallerHardens(c, name, hardening))
                        .Select(c =>
                            $"{c.Identifier.Text} takes the schema {name} starts and does not pass it to TraxSchemaHardening.Apply"
                        )
                );
            }
        }
        return offenders;
    }

    // Whether caller either does not call start, or keeps what start returns in a variable and
    // passes that variable to a method that applies the hardening.
    private static bool CallerHardens(
        MethodDeclarationSyntax caller,
        string start,
        HashSet<string> hardening
    )
    {
        var calls = caller
            .DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(i => string.Equals(CalledName(i), start, StringComparison.Ordinal))
            .ToList();
        if (calls.Count == 0)
            return true;

        return calls.TrueForAll(call =>
            call.Parent?.Parent is VariableDeclaratorSyntax { Identifier.Text: var kept }
            && caller
                .DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Any(i =>
                    (IsHardening(i) || hardening.Contains(CalledName(i) ?? string.Empty))
                    && i.ArgumentList.Arguments.Any(a =>
                        a.Expression is IdentifierNameSyntax { Identifier.Text: var passed }
                        && string.Equals(passed, kept, StringComparison.Ordinal)
                    )
                )
        );
    }

    private static bool IsHardening(InvocationExpressionSyntax i) =>
        i.Expression
            is MemberAccessExpressionSyntax
            {
                Name.Identifier.Text: "Apply",
                Expression: IdentifierNameSyntax { Identifier.Text: "TraxSchemaHardening" },
            };

    private static string? CalledName(InvocationExpressionSyntax i) =>
        i.Expression switch
        {
            MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
            IdentifierNameSyntax id => id.Identifier.Text,
            GenericNameSyntax g => g.Identifier.Text,
            _ => null,
        };
}
