namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items;

/// <summary>Tracker's <c>FileWorkInput</c>, which <c>Mutation.fileWork</c> takes as its one <c>input</c>.</summary>
public sealed record FileWorkInput
{
    public required string IdempotencyKey { get; init; }
    public required string Title { get; init; }
    public required ItemKind Kind { get; init; }
}
