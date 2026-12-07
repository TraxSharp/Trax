using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Trax.Core.Exceptions;
using Trax.Effect.Utils;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Scheduler.Services.RunExecutor;

/// <summary>
/// Reads a remote run's output on the calling side, shared by the HTTP and Lambda run executors.
/// </summary>
/// <remarks>
/// A concrete declared output is read into itself, whatever type the response names. An interface
/// or abstract declared output cannot be read into, so the response's <c>OutputType</c> picks the
/// implementation, but only from the concrete types already loaded in this process that implement
/// the declared type, matched by name, and only one the train's author put in reach: a type in the
/// declared type's own assembly, in the train's assembly, or listed by a <c>[JsonDerivedType]</c> on
/// the declared type. Nothing is loaded by the name a response gives, and a name that matches no
/// such implementation is refused (see scheduler/0006).
/// <para>
/// Public because Trax.Scheduler.Lambda ships as a separate package and calls it. A package that
/// reached it through InternalsVisibleTo would break with MissingMethodException the first time a
/// consumer pulled in a newer Trax.Scheduler than it was built against. It is hidden from
/// IntelliSense because it is plumbing between the Trax packages, not something to call.
/// </para>
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/scheduler-api/add-trax-job-runner#infrastructure-types">SDK reference</seealso>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RemoteRunOutput
{
    private static readonly ConcurrentDictionary<Type, Implementations> Cache = new();

    /// <summary>
    /// Deserializes <paramref name="outputJson"/> into <paramref name="declaredOutput"/>, or into
    /// the loaded implementation of it that <paramref name="namedType"/> names.
    /// </summary>
    /// <exception cref="TrainException">
    /// The declared output is an interface or abstract type and <paramref name="namedType"/> names
    /// no loaded implementation of it.
    /// </exception>
    public static object? Read(string? outputJson, Type declaredOutput, string? namedType) =>
        Read(outputJson, declaredOutput, namedType, trainAssemblies: []);

    /// <summary>
    /// Deserializes <paramref name="outputJson"/> into <paramref name="declaredOutput"/>, or into
    /// the loaded implementation of it that <paramref name="namedType"/> names, when that
    /// implementation is in the declared type's assembly, in one of
    /// <paramref name="trainAssemblies"/> (those of the train's interface and class), or listed by
    /// a <c>[JsonDerivedType]</c> on the declared type.
    /// </summary>
    /// <exception cref="TrainException">
    /// The declared output is an interface or abstract type and <paramref name="namedType"/> names
    /// no such implementation of it.
    /// </exception>
    public static object? Read(
        string? outputJson,
        Type declaredOutput,
        string? namedType,
        IReadOnlyCollection<Assembly> trainAssemblies
    )
    {
        if (outputJson is null)
            return null;

        return JsonSerializer.Deserialize(
            outputJson,
            ReadAs(declaredOutput, namedType, trainAssemblies),
            TraxJsonSerializationOptions.ManifestProperties
        );
    }

    /// <summary>
    /// The assemblies of the train <paramref name="trainName"/> names (its interface and its
    /// class), as <paramref name="discovery"/> registers it: where an implementation of an
    /// interface or abstract output may come from, besides the output's own assembly. Empty when
    /// the train is not registered here.
    /// </summary>
    public static IReadOnlyCollection<Assembly> TrainAssemblies(
        ITrainDiscoveryService? discovery,
        string trainName
    ) =>
        discovery
            ?.DiscoverTrains()
            .Where(r =>
                string.Equals(r.ServiceType.FullName, trainName, StringComparison.Ordinal)
                || string.Equals(r.ImplementationType.FullName, trainName, StringComparison.Ordinal)
            )
            .SelectMany(r => new[] { r.ServiceType.Assembly, r.ImplementationType.Assembly })
            .Distinct()
            .ToList()
        ?? [];

    internal static Type ReadAs(Type declaredOutput, string? namedType) =>
        ReadAs(declaredOutput, namedType, trainAssemblies: []);

    internal static Type ReadAs(
        Type declaredOutput,
        string? namedType,
        IReadOnlyCollection<Assembly> trainAssemblies
    )
    {
        if (!declaredOutput.IsInterface && !declaredOutput.IsAbstract)
            return declaredOutput;

        if (
            namedType is not null
            && Lookup(declaredOutput, namedType) is { } implementation
            && InReach(declaredOutput, implementation, trainAssemblies)
        )
            return implementation;

        throw new TrainException(
            $"The remote run returned output of type '{namedType ?? "(none)"}', which is not an "
                + $"implementation of the declared output type '{declaredOutput.FullName}' from "
                + "its own assembly, the train's assembly, or a [JsonDerivedType] it lists."
        );
    }

    /// <summary>
    /// Whether <paramref name="implementation"/> is one the train's author put in reach of the
    /// declared output: in its assembly, in the train's, or named by a <c>[JsonDerivedType]</c> on
    /// it. Any other loaded implementation (a framework's, another library's) is not read into,
    /// whatever a response names.
    /// </summary>
    private static bool InReach(
        Type declaredOutput,
        Type implementation,
        IReadOnlyCollection<Assembly> trainAssemblies
    ) =>
        implementation.Assembly == declaredOutput.Assembly
        || trainAssemblies.Contains(implementation.Assembly)
        || declaredOutput
            .GetCustomAttributes<JsonDerivedTypeAttribute>(inherit: false)
            .Any(a => a.DerivedType == implementation);

    private static Type? Lookup(Type declaredOutput, string namedType)
    {
        var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies().Length;
        var implementations = Cache.GetOrAdd(declaredOutput, Scan);

        if (implementations.Find(namedType, out var found))
            return found;

        // An assembly loaded since the scan may hold it. Rescan only when that is possible, so a
        // name that matches nothing does not cost a scan on every run.
        if (implementations.AssemblyCount == loadedAssemblies)
            return null;

        implementations = Scan(declaredOutput);
        Cache[declaredOutput] = implementations;
        return implementations.Find(namedType, out found) ? found : null;
    }

    private static Implementations Scan(Type declaredOutput)
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var byName = new Dictionary<string, Type?>(StringComparer.Ordinal);

        foreach (var type in assemblies.Where(a => !a.IsDynamic).SelectMany(LoadableTypes))
        {
            if (
                type.IsAbstract
                || type.IsInterface
                || type.ContainsGenericParameters
                || !declaredOutput.IsAssignableFrom(type)
            )
                continue;

            foreach (var name in new[] { type.FullName, type.AssemblyQualifiedName })
                if (name is not null)
                    // Two loaded implementations sharing a name are ambiguous, so neither is read.
                    byName[name] = byName.ContainsKey(name) ? null : type;
        }

        return new Implementations(byName, assemblies.Length);
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    private sealed record Implementations(Dictionary<string, Type?> ByName, int AssemblyCount)
    {
        public bool Find(string name, out Type? type) =>
            ByName.TryGetValue(name, out type) && type is not null;
    }
}
