namespace Trax.Core.Junction;

/// <summary>Makes the junctions a plain train's bound steps run as.</summary>
internal sealed class PlainBoundJunctions : IBoundJunctions
{
    public static readonly PlainBoundJunctions Instance = new();

    private PlainBoundJunctions() { }

    public IJunction<IReadOnlyList<object?>, TOut> Create<TOut>(BoundRun run, object? target) =>
        new BoundJunction<TOut>(run, target);
}
