using System.Collections.Concurrent;
using System.Reflection;

namespace Trax.Core.Utils;

/// <summary>
/// Whether a junction or a train declares its output nullable, so it may answer null. A
/// <see cref="Nullable{T}"/> output is nullable by its type. A reference type's annotation is erased
/// from the generic argument at run time, so it is read from the declaration instead: a junction's
/// <c>Run</c> return type, a train's <c>Junctions()</c> return type. Anything the compiler did not
/// annotate (a nullable-oblivious assembly, an output that is a type parameter) counts as not
/// nullable, so a null there still fails the run. Read once per type.
/// </summary>
internal static class NullableOutput
{
    private const BindingFlags InstanceMethods =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly ConcurrentDictionary<Type, bool> Junctions = new();
    private static readonly ConcurrentDictionary<Type, bool> Trains = new();

    /// <summary>Whether <paramref name="junction"/>'s <c>Run(<paramref name="input"/>)</c> may answer null.</summary>
    public static bool OfJunction(Type junction, Type input, Type output) =>
        IsNullableValueType(output)
        || Junctions.GetOrAdd(
            junction,
            static (type, input) => Annotated(type.GetMethod("Run", InstanceMethods, [input]), 0),
            input
        );

    /// <summary>Whether <paramref name="train"/>'s <c>Junctions()</c> declares a nullable output.</summary>
    public static bool OfTrain(Type train, Type output) =>
        IsNullableValueType(output)
        || Trains.GetOrAdd(
            train,
            static type => Annotated(type.GetMethod("Junctions", InstanceMethods, []), 0, 1)
        );

    private static bool IsNullableValueType(Type type) =>
        Nullable.GetUnderlyingType(type) is not null;

    /// <summary>
    /// Whether the generic argument <paramref name="path"/> leads to, inside
    /// <paramref name="method"/>'s return type, is annotated nullable.
    /// </summary>
    private static bool Annotated(MethodInfo? method, params int[] path)
    {
        if (method is null)
            return false;

        var info = new NullabilityInfoContext().Create(method.ReturnParameter);
        foreach (var index in path)
        {
            if (index >= info.GenericTypeArguments.Length)
                return false;
            info = info.GenericTypeArguments[index];
        }

        return info.ReadState == NullabilityState.Nullable;
    }
}
