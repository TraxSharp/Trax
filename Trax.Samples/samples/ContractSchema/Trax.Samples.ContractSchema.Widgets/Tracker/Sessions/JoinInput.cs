namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>Tracker's <c>JoinInput</c>, which <c>Mutation.joinSession</c> takes as its one <c>input</c>.</summary>
public sealed record JoinInput
{
    public required string IdempotencyKey { get; init; }
    public required string Session { get; init; }
}
