using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// Shipped code that reads the clock can be handed one. <c>TimeProvider.System</c> appears in
/// <c>src</c> only as the default where no clock was passed: the right side of <c>??</c>, an
/// argument (a DI registration, an overload passing it to one that takes a clock), or a field or
/// property default in a type that also takes a <c>TimeProvider</c> (a constructor or method
/// parameter, or a settable property). A type that reads <c>TimeProvider.System</c> and takes no
/// clock at all runs its tests on the wall clock, and that is what this refuses.
///
/// <para>Not ADR-enforcing: it holds the clock rule in the root <c>AGENTS.md</c> (the analyzer
/// profile), which bans reading the clock directly; the ban came with the profile rather than from
/// a choice between options.</para>
/// </summary>
[TestFixture]
public class ClockIsInjectableTests
{
    /// <summary>The real clock read on purpose, by type and member, each with its reason.</summary>
    private static readonly Dictionary<string, string> RealClockOnPurpose = new(
        StringComparer.Ordinal
    )
    {
        // An EF stub the providers translate to the database's now(); its body runs only outside a
        // query or on the in-memory provider, where there is no database clock to read.
        ["DatabaseFunctions.UtcNow"] = "the database's clock, read in process only outside a query",
        // Time passing on a host under test is real time, so the feature driver waits it out on the
        // real clock; the host's own clock comes from its container.
        ["HostDriver.RealTime"] = "real time a host runs in, not the host's clock",
    };

    [Test]
    public void TimeProviderSystem_IsOnlyADefault()
    {
        var files = SourceFilesInSrc().ToList();
        files.Should().NotBeEmpty("the scan found no source under any src/ folder");

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(MonorepoRoot.Path, file).Replace('\\', '/');
            offenders.AddRange(Offenders(File.ReadAllText(file)).Select(o => $"{rel}: {o}"));
        }

        offenders
            .Should()
            .BeEmpty(
                "code that reads the clock takes a TimeProvider (root AGENTS.md, The analyzer "
                    + "profile); TimeProvider.System is only the default when none is passed. Give "
                    + "the type a constructor or parameter that takes one, or add the member to "
                    + $"{nameof(RealClockOnPurpose)} with its reason. Offenders:\n  "
                    + string.Join("\n  ", offenders)
            );
    }

    [TestCase(
        "public class C { public DateTimeOffset Now() => TimeProvider.System.GetUtcNow(); }",
        "C.Now"
    )]
    [TestCase(
        "public class C { private readonly TimeProvider _clock = TimeProvider.System; }",
        "C._clock"
    )]
    public void Guard_flags_a_type_that_cannot_be_handed_a_clock(string source, string expected) =>
        Offenders(source).Should().Equal(expected);

    [TestCase(
        "public class C(TimeProvider? clock) { private readonly TimeProvider _c = clock ?? TimeProvider.System; }"
    )]
    [TestCase(
        "public class C { public C() : this(TimeProvider.System) { } public C(TimeProvider clock) { } }"
    )]
    [TestCase(
        "public class C(int x) { private readonly TimeProvider _c = TimeProvider.System; public C(int x, TimeProvider clock) : this(x) => _c = clock; }"
    )]
    [TestCase(
        "public class C { internal TimeProvider Clock { get; init; } = TimeProvider.System; }"
    )]
    [TestCase(
        "public static class R { public static void Add(IServiceCollection s) => s.AddSingleton(TimeProvider.System); }"
    )]
    public void Guard_leaves_a_default_alone(string source) => Offenders(source).Should().BeEmpty();

    // Each use of TimeProvider.System in a type that cannot be handed a clock, as Type.Member.
    private static List<string> Offenders(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

        return root.DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Where(access =>
                access.ToString() is "TimeProvider.System" or "System.TimeProvider.System"
                && !IsADefault(access)
            )
            .Select(access =>
                (
                    Type: access.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault(),
                    Access: access
                )
            )
            .Where(use => use.Type is null || !TakesAClock(use.Type))
            .Select(use => $"{use.Type?.Identifier.Text ?? "<top level>"}.{MemberName(use.Access)}")
            .Where(name => !RealClockOnPurpose.ContainsKey(name))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    // The right side of ??, or an argument handed to something that takes a clock.
    private static bool IsADefault(MemberAccessExpressionSyntax access) =>
        access.Parent switch
        {
            BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression) =>
                coalesce.Right == access,
            ArgumentSyntax => true,
            _ => false,
        };

    private static bool TakesAClock(TypeDeclarationSyntax type)
    {
        var parameters = type.DescendantNodes().OfType<ParameterSyntax>().Select(p => p.Type);
        var settable = type
            .Members.OfType<PropertyDeclarationSyntax>()
            .Where(p =>
                p.AccessorList?.Accessors.Any(a =>
                    a.IsKind(SyntaxKind.SetAccessorDeclaration)
                    || a.IsKind(SyntaxKind.InitAccessorDeclaration)
                ) == true
            )
            .Select(p => p.Type);

        return parameters.Concat(settable).Any(IsTimeProvider);
    }

    private static bool IsTimeProvider(TypeSyntax? type) =>
        type?.ToString().TrimEnd('?') is "TimeProvider" or "System.TimeProvider";

    private static string MemberName(SyntaxNode node)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case MethodDeclarationSyntax method:
                    return method.Identifier.Text;
                case PropertyDeclarationSyntax property:
                    return property.Identifier.Text;
                case ConstructorDeclarationSyntax:
                    return "ctor";
                case VariableDeclaratorSyntax variable:
                    return variable.Identifier.Text;
                case TypeDeclarationSyntax:
                    return "?";
            }
        }

        return "?";
    }

    private static IEnumerable<string> SourceFilesInSrc() =>
        Directory
            .GetDirectories(MonorepoRoot.Path, "Trax.*")
            .SelectMany(folder =>
                new[] { Path.Combine(folder, "src"), Path.Combine(folder, "dotnet", "src") }
            )
            .Where(Directory.Exists)
            .SelectMany(src => Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            .Where(path =>
                !path.Split(Path.DirectorySeparatorChar)
                    .Any(part => part is "bin" or "obj" or "node_modules")
            );
}
