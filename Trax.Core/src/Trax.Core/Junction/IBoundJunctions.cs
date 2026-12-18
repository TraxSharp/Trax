namespace Trax.Core.Junction;

/// <summary>
/// Makes the junction a bound step runs as. A plain train runs it as a
/// <see cref="BoundJunction{TOut}"/>; a <c>ServiceTrain</c> supplies one that records the step
/// as it records a junction class.
/// </summary>
internal interface IBoundJunctions
{
    /// <summary>A junction that runs <paramref name="run"/> on <paramref name="target"/>.</summary>
    IJunction<IReadOnlyList<object?>, TOut> Create<TOut>(BoundRun run, object? target);
}
