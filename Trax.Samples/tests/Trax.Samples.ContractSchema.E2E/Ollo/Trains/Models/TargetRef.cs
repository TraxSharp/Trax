namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record TargetRef
{
    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.TargetType Type { get; init; }

    public required string Id { get; init; }
}
