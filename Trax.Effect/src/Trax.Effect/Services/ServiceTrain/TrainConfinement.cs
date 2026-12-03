using System.Collections.Concurrent;
using Trax.Effect.Attributes;

namespace Trax.Effect.Services.ServiceTrain;

/// <summary>
/// The <see cref="TraxConfinedAttribute"/>s on a train's class and every class it derives from,
/// read once per class, since <c>ServiceTrain</c> checks them on every run.
/// </summary>
internal static class TrainConfinement
{
    private static readonly ConcurrentDictionary<Type, TraxConfinedAttribute[]> Cache = new();

    public static TraxConfinedAttribute[] Of(Type train) =>
        Cache.GetOrAdd(
            train,
            static t =>
            {
                var found = new List<TraxConfinedAttribute>();
                for (var type = t; type is not null; type = type.BaseType)
                    found.AddRange(
                        type.GetCustomAttributes(typeof(TraxConfinedAttribute), inherit: false)
                            .OfType<TraxConfinedAttribute>()
                    );
                return [.. found];
            }
        );
}
