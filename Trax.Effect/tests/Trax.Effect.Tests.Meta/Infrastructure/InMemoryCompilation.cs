using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Trax.Core.Extensions;

namespace Trax.Effect.Tests.Meta.Infrastructure;

/// <summary>
/// Compiles a snippet in memory against every assembly this test runs with, Trax.Core and
/// Trax.Effect among them, for tests of what Trax.Effect's generator and analyzer do to it.
/// </summary>
internal static class InMemoryCompilation
{
    public static CSharpCompilation Of(string source) =>
        CSharpCompilation.Create(
            "Probe",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES").NotNull())
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

    /// <summary>Warnings and errors, as <c>ID: message</c>.</summary>
    public static List<string> Problems(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d =>
                $"{d.Id}: {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}"
            )
            .ToList();

    /// <summary>What <paramref name="analyzer"/> reports on <paramref name="compilation"/>.</summary>
    public static async Task<ImmutableArray<Diagnostic>> Analyze(
        CSharpCompilation compilation,
        DiagnosticAnalyzer analyzer
    ) =>
        await compilation
            .WithAnalyzers([analyzer])
            .GetAnalyzerDiagnosticsAsync()
            .ConfigureAwait(false);
}
