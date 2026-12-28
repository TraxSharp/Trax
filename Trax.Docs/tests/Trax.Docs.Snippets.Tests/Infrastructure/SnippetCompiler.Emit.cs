using Microsoft.CodeAnalysis;

namespace Trax.Docs.Snippets.Tests.Infrastructure;

public static partial class SnippetCompiler
{
    /// <summary>
    /// Compiles <paramref name="unit"/> as <see cref="DiagnoseAsync"/> does, as an assembly named
    /// <paramref name="assemblyName"/>, and writes it to <paramref name="path"/>, for a test that
    /// runs what a page builds rather than only compiling it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The unit does not compile; the message lists why.</exception>
    public static async Task EmitAsync(SnippetUnit unit, string assemblyName, string path)
    {
        ArgumentNullException.ThrowIfNull(unit);
        var compilation = await CompileAsync(
                assemblyName,
                unit.Page,
                unit.Fences,
                ImplicitUsings,
                await References.Value.ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        var result = compilation.Emit(path);
        if (!result.Success)
            throw new InvalidOperationException(
                $"{unit} does not compile:\n  " + string.Join("\n  ", Report(compilation))
            );
    }
}
