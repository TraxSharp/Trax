using Trax.Core.Junction;

namespace Trax.Effect.Services.EffectJunction;

/// <summary>Makes the junctions a service train's bound steps run as.</summary>
internal sealed class BoundEffectJunctions : IBoundJunctions
{
    public static readonly BoundEffectJunctions Instance = new();

    private BoundEffectJunctions() { }

    public IJunction<IReadOnlyList<object?>, TOut> Create<TOut>(BoundRun run, object? target) =>
        new BoundEffectJunction<TOut>(run, target);
}
