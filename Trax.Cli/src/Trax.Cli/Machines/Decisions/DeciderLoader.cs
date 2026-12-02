using System.Reflection;
using Trax.Core.Decisions;
using Trax.Core.Extensions;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// Makes the decider <c>trax machine eval --decider</c> names: a public class in an assembly the user built, implementing
/// <see cref="IDecider"/> with a public parameterless constructor, such as a rule table that stands in for a model. The
/// assembly loads as <c>--trains</c> assemblies do (<see cref="MachineLoader.LoadAssembly"/>), so its reference to
/// Trax.Core binds to the CLI's own.
/// </summary>
/// <remarks>
/// The decider's code runs in the CLI's process, so it is named on the command line only, like the System One
/// endpoint, never by the lexicon or the host file.
/// </remarks>
internal static class DeciderLoader
{
    /// <summary>
    /// The decider <paramref name="typeName"/> names in the assembly, or the only one it holds when no name is given.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The assembly is missing or not .NET, holds no decider, holds several and none is named, or the name is not one
    /// of them.
    /// </exception>
    internal static IDecider Load(string assemblyPath, string? typeName)
    {
        var assembly = MachineLoader.LoadAssembly(assemblyPath);
        var name = Path.GetFileName(assemblyPath);
        var deciders = Deciders(assembly);
        Type type;
        if (typeName is not null)
            type =
                deciders.FirstOrDefault(t =>
                    string.Equals(t.FullName, typeName, StringComparison.Ordinal)
                )
                ?? throw new InvalidOperationException(
                    $"'{typeName}' is not a decider in {name}. A decider is a public class implementing IDecider with "
                        + $"a public parameterless constructor.{Listed(deciders)}"
                );
        else if (deciders.Count == 1)
            type = deciders[0];
        else if (deciders.Count == 0)
            throw new InvalidOperationException(
                $"{name} holds no decider. A decider is a public class implementing IDecider with a public "
                    + "parameterless constructor, built against the Trax.Core this CLI carries."
            );
        else
            throw new InvalidOperationException(
                $"{name} holds {deciders.Count} deciders; pass --decider-type <FullName> to pick one.{Listed(deciders)}"
            );
        return (IDecider)Activator.CreateInstance(type).NotNull();
    }

    // Every public, concrete IDecider with a public parameterless constructor among the types that load. A type that
    // does not (one on a framework the CLI does not carry, such as ASP.NET Core) is skipped, not fatal.
    private static List<Type> Deciders(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.OfType<Type>().ToArray();
        }
        return types
            .Where(t =>
                t.IsVisible
                && typeof(IDecider).IsAssignableFrom(t)
                && t is { IsAbstract: false, IsInterface: false }
                && t.GetConstructor(Type.EmptyTypes) is not null
            )
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
    }

    private static string Listed(List<Type> deciders) =>
        deciders.Count == 0 ? "" : "\n  " + string.Join("\n  ", deciders.Select(t => t.FullName));
}
