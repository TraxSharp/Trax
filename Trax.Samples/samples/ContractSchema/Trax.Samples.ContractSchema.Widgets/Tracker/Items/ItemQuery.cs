namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items;

/// <summary>The arguments of <c>Query.item</c>, one property each.</summary>
public sealed record ItemQuery
{
    public required string Owner { get; init; }
    public required string Repo { get; init; }
    public required int Number { get; init; }
}
