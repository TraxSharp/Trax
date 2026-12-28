using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.StateMachine.Tests.Meta.Tests;

/// <summary>
/// A C# test that runs or reads the TypeScript engine carries
/// <c>[Category(Categories.CrossEngine)]</c>, on itself or on its fixture. CI's C# suite leaves
/// out <c>ts/</c> changes and the conformance suite selects on the category, so an unmarked one
/// never runs for a change to the TypeScript engine alone.
///
/// <para>
/// A test touches the engine when it, or a member of its class it calls (directly or through
/// others), names <c>TwinEngine</c> or <c>TypeScriptEngineRoot</c>, or starts <c>"node"</c>. A
/// <c>[SetUp]</c> or <c>[OneTimeSetUp]</c> that does puts the whole fixture on the engine.
/// </para>
///
/// <para>Not ADR-enforcing: it holds a CI selection rule (Trax.StateMachine/AGENTS.md) that was
/// adopted with the suites, not chosen between options.</para>
/// </summary>
[TestFixture]
public class CrossEngineCategoryTests
{
    private static readonly HashSet<string> EngineNames = new(StringComparer.Ordinal)
    {
        "TwinEngine",
        "TypeScriptEngineRoot",
    };

    private static readonly HashSet<string> TestAttributes = new(StringComparer.Ordinal)
    {
        "Test",
        "TestCase",
        "TestCaseSource",
    };

    private static readonly HashSet<string> FixtureSetUps = new(StringComparer.Ordinal)
    {
        "SetUp",
        "OneTimeSetUp",
    };

    [Test]
    public void TestsThatTouchTheTypeScriptEngine_AreCategorisedCrossEngine()
    {
        var files = SourceFiles
            .CSharp("tests")
            .Where(file => !file.Contains("Tests.Meta", StringComparison.Ordinal))
            .ToList();

        files.Should().NotBeEmpty("the scan found no test source under tests/");

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var rel = RepoRoot.Relative(file);
            offenders.AddRange(Unmarked(File.ReadAllText(file)).Select(name => $"{rel}: {name}"));
        }

        offenders
            .Should()
            .BeEmpty(
                "a test that runs or reads the TypeScript engine is marked "
                    + "[Category(Categories.CrossEngine)] (Trax.StateMachine/AGENTS.md), or a change "
                    + "to ts/ alone never runs it. Mark the test or its fixture. Unmarked:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [TestCase(
        "public class T { [Test] public void A() { TwinEngine.Run(); } }",
        "T.A"
    )]
    [TestCase(
        "public class T { [Test] public void A() => Helper(); private void Helper() { var p = FixturePaths.TypeScriptEngineRoot; } }",
        "T.A"
    )]
    [TestCase(
        "public class T { [OneTimeSetUp] public void S() { Start(\"node\"); } [Test] public void A() { } }",
        "T"
    )]
    public void Guard_flags_an_unmarked_test_that_touches_the_engine(string source, string expected) =>
        Unmarked(source).Should().Equal(expected);

    [TestCase(
        "[Category(Categories.CrossEngine)] public class T { [Test] public void A() { TwinEngine.Run(); } }"
    )]
    [TestCase(
        "public class T { [Test, Category(Categories.CrossEngine)] public void A() { TwinEngine.Run(); } [Test] public void B() { } }"
    )]
    [TestCase("public class T { [Test] public void A() { var n = \"nodes\"; } }")]
    public void Guard_leaves_marked_and_unrelated_tests_alone(string source) =>
        Unmarked(source).Should().BeEmpty();

    // The unmarked fixtures ("Class") and tests ("Class.Method") in one file.
    private static List<string> Unmarked(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var unmarked = new List<string>();

        foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (IsCrossEngine(type.AttributeLists))
                continue;

            var methods = type.Members.OfType<MethodDeclarationSyntax>().ToList();
            var touching = Touching(methods);

            if (methods.Exists(m => touching.Contains(m.Identifier.Text) && Has(m, FixtureSetUps)))
            {
                unmarked.Add(type.Identifier.Text);
                continue;
            }

            unmarked.AddRange(
                methods
                    .Where(m =>
                        Has(m, TestAttributes)
                        && touching.Contains(m.Identifier.Text)
                        && !IsCrossEngine(m.AttributeLists)
                    )
                    .Select(m => $"{type.Identifier.Text}.{m.Identifier.Text}")
            );
        }

        return unmarked;
    }

    // The methods that name the engine, and those that reach one of them through calls in the class.
    private static HashSet<string> Touching(List<MethodDeclarationSyntax> methods)
    {
        var touching = methods
            .Where(m => NamesTheEngine(m))
            .Select(m => m.Identifier.Text)
            .ToHashSet(StringComparer.Ordinal);

        bool grew;
        do
        {
            grew = false;
            foreach (var method in methods.Where(m => !touching.Contains(m.Identifier.Text)))
            {
                var calls = method
                    .DescendantNodes()
                    .OfType<IdentifierNameSyntax>()
                    .Any(id => touching.Contains(id.Identifier.Text));
                if (calls && touching.Add(method.Identifier.Text))
                    grew = true;
            }
        } while (grew);

        return touching;
    }

    private static bool NamesTheEngine(SyntaxNode node) =>
        node.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Any(id => EngineNames.Contains(id.Identifier.Text))
        || node.DescendantNodes()
            .OfType<LiteralExpressionSyntax>()
            .Any(literal =>
                literal.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(literal.Token.ValueText, "node", StringComparison.Ordinal)
            );

    private static bool Has(MethodDeclarationSyntax method, HashSet<string> names) =>
        method
            .AttributeLists.SelectMany(list => list.Attributes)
            .Any(attribute => names.Contains(Name(attribute)));

    private static bool IsCrossEngine(SyntaxList<AttributeListSyntax> lists) =>
        lists
            .SelectMany(list => list.Attributes)
            .Any(attribute =>
                string.Equals(Name(attribute), "Category", StringComparison.Ordinal)
                && attribute.ArgumentList?.Arguments.Any(argument =>
                    argument.Expression.ToString()
                        is "Categories.CrossEngine"
                            or "\"CrossEngine\""
                ) == true
            );

    private static string Name(AttributeSyntax attribute)
    {
        var name = attribute.Name.ToString();
        var last = name[(name.LastIndexOf('.') + 1)..];
        return last.EndsWith("Attribute", StringComparison.Ordinal) ? last[..^"Attribute".Length] : last;
    }
}
