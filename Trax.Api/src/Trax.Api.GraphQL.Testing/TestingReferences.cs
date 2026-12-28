using System.Reflection;

namespace Trax.Api.GraphQL.Testing;

/// <summary>The <c>*.Testing</c> assemblies an assembly references, which a host must not.</summary>
internal static class TestingReferences
{
    public static IReadOnlyList<string> Of(Assembly assembly) =>
        [
            .. assembly
                .GetReferencedAssemblies()
                .Select(a => a.Name ?? "")
                .Where(n => n.EndsWith(".Testing", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];
}
