using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Trax.Core.Tests.Meta.Tests;

/// <summary>
/// A package a host wires Trax up from ships <c>build/&lt;id&gt;.props</c>, which adds the
/// namespaces of its registration extensions as global usings, and
/// <c>buildTransitive/&lt;id&gt;.props</c>, which imports it for a project that gets the package
/// through another. Each namespace a props file names is one the package declares and that holds a
/// public static class of extension methods; both files are packed where NuGet looks for them; the
/// usings honour the <c>TraxImplicitUsings</c> opt-out; and no namespace is listed twice. This
/// scans every folder, not only Trax.Core.
///
/// <para>Not ADR-enforcing: it checks the packaging is wired the way
/// <c>/docs/reference/packages#namespaces-a-package-imports-for-you</c> describes it.</para>
/// </summary>
[TestFixture]
public class PackageImplicitUsingsTests
{
    private static IEnumerable<string> ProjectsWithImplicitUsings() =>
        CiFolders
            .Dotnet.Select(folder => MonorepoRoot.Combine(folder, "src"))
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateDirectories)
            .Where(project => File.Exists(BuildProps(project)))
            .Select(project => Path.GetRelativePath(MonorepoRoot.Path, project))
            .Order(StringComparer.Ordinal);

    private static string Id(string project) => Path.GetFileName(project);

    private static string BuildProps(string project) =>
        Path.Combine(project, "build", Id(project) + ".props");

    private static string TransitiveProps(string project) =>
        Path.Combine(project, "buildTransitive", Id(project) + ".props");

    private static IReadOnlyList<string> Usings(string project) =>
        XDocument
            .Load(BuildProps(MonorepoRoot.Combine(project)))
            .Descendants("Using")
            .Select(u => u.Attribute("Include")?.Value ?? "")
            .ToList();

    [Test]
    public void SomePackagesShipImplicitUsings() =>
        ProjectsWithImplicitUsings()
            .Should()
            .Contain(
                Path.Combine("Trax.Effect", "src", "Trax.Effect"),
                "Trax.Effect adds Trax.Effect.Extensions, where AddTrax is"
            );

    [TestCaseSource(nameof(ProjectsWithImplicitUsings))]
    public async Task EachNamespace_IsDeclaredByThePackage_AndHoldsAPublicStaticExtensionClass(
        string project
    )
    {
        var usings = Usings(project);
        usings.Should().NotBeEmpty($"{BuildProps(project)} names no namespace");

        var sources = Directory
            .EnumerateFiles(MonorepoRoot.Combine(project), "*.cs", SearchOption.AllDirectories)
            .Where(f =>
                !f.Contains(
                    $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
                && !f.Contains(
                    $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
            )
            .ToList();
        var withExtensions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in sources)
        {
            var root = CSharpSyntaxTree
                .ParseText(await File.ReadAllTextAsync(file).ConfigureAwait(false))
                .GetCompilationUnitRoot();
            withExtensions.UnionWith(
                root.Members.OfType<BaseNamespaceDeclarationSyntax>()
                    .Where(ns =>
                        ns.Members.OfType<ClassDeclarationSyntax>().Any(IsPublicExtensionClass)
                    )
                    .Select(ns => ns.Name.ToString())
            );
        }

        usings
            .Where(u => !withExtensions.Contains(u))
            .Should()
            .BeEmpty(
                $"each namespace {BuildProps(project)} adds must be one {Id(project)} declares, "
                    + "holding a public static class of extension methods a host calls"
            );
    }

    [TestCaseSource(nameof(ProjectsWithImplicitUsings))]
    public void TheUsings_HonourTheOptOut(string project)
    {
        var groups = XDocument
            .Load(BuildProps(MonorepoRoot.Combine(project)))
            .Descendants("ItemGroup")
            .Where(g => g.Elements("Using").Any())
            .ToList();

        groups
            .Should()
            .AllSatisfy(g =>
                (g.Attribute("Condition")?.Value ?? "")
                    .Should()
                    .Contain("'$(TraxImplicitUsings)' != 'false'")
                    .And.Contain("'$(ImplicitUsings)' == 'enable'")
            );
    }

    [TestCaseSource(nameof(ProjectsWithImplicitUsings))]
    public void TheTransitiveProps_ImportsTheBuildProps(string project)
    {
        var transitive = TransitiveProps(MonorepoRoot.Combine(project));
        File.Exists(transitive).Should().BeTrue($"{project} must ship {TransitiveProps(project)}");

        XDocument
            .Load(transitive)
            .Descendants("Import")
            .Select(i => i.Attribute("Project")?.Value)
            .Should()
            .Contain($"$(MSBuildThisFileDirectory)../build/{Id(project)}.props");
    }

    [TestCaseSource(nameof(ProjectsWithImplicitUsings))]
    public void BothPropsFiles_ArePacked(string project)
    {
        var id = Id(project);
        var packed = XDocument
            .Load(MonorepoRoot.Combine(project, id + ".csproj"))
            .Descendants("None")
            .Where(n => string.Equals(n.Attribute("Pack")?.Value, "true", StringComparison.Ordinal))
            .Select(n =>
                (
                    File: n.Attribute("Update")?.Value ?? n.Attribute("Include")?.Value,
                    PackagePath: n.Attribute("PackagePath")?.Value
                )
            )
            .ToList();

        packed
            .Should()
            .Contain(($"build/{id}.props", $"build/{id}.props"))
            .And.Contain(($"buildTransitive/{id}.props", $"buildTransitive/{id}.props"));
    }

    [Test]
    public void NoNamespace_IsAddedByTwoPackages()
    {
        var twice = ProjectsWithImplicitUsings()
            .SelectMany(p => Usings(p).Select(u => (Using: u, Project: p)))
            .GroupBy(x => x.Using, StringComparer.Ordinal)
            .Where(g => g.Skip(1).Any())
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.Project))}")
            .ToList();

        twice
            .Should()
            .BeEmpty("a namespace belongs to the one package that declares its extensions");
    }

    private static bool IsPublicExtensionClass(ClassDeclarationSyntax c) =>
        c.Modifiers.Any(SyntaxKind.PublicKeyword)
        && c.Modifiers.Any(SyntaxKind.StaticKeyword)
        && c.Members.OfType<MethodDeclarationSyntax>()
            .Any(m =>
                m.Modifiers.Any(SyntaxKind.PublicKeyword)
                && m.ParameterList.Parameters.FirstOrDefault() is { } first
                && first.Modifiers.Any(SyntaxKind.ThisKeyword)
            );
}
