namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

public record FilingOffer
{
    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FilingKind Kind { get; init; }

    /// <summary>Opaque, sent back.</summary>
    public required string How { get; init; }

    public required string Name { get; init; }

    public required global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FilingTarget Target { get; init; }

    public required bool Titled { get; init; }

    public required bool Quotes { get; init; }

    /// <summary>0: no limit of the server's.</summary>
    public required int MaxLength { get; init; }
}
